using UnityGameTranslator.Common;

namespace UnityGameTranslator.Manager.Core.Extraction;

/// <summary>One line whose text, as the player reads it, Apply would change.</summary>
/// <param name="Key">The game's text.</param>
/// <param name="Before">What the game's file shows for it now (empty when it held no translation).</param>
/// <param name="Now">What it shows after Apply.</param>
/// <param name="Validated">The line was a person's (H, V): what they read first (§18).</param>
public sealed record ChangedLine(string Key, string Before, string Now, bool Validated = false);

/// <summary>What Apply would change, read from the two files: the lines it takes out, the lines it adds, and the lines whose text changes — the only ones to read.</summary>
/// <param name="TakenOut">Lines of the game's file the applied file no longer holds (the optimization's: each reproduced word for word by a template, TemplateDeduction's step 5).</param>
/// <param name="Added">Lines the applied file holds that the game's did not: templates, the terms' lines, the texts a template needs.</param>
public sealed record OptimizationChanges(IReadOnlyList<ChangedLine> Changed, int TakenOut, int Added)
{
    /// <summary>The table the Manager shows (the shape of a step's result).</summary>
    public PhaseResult Table() => new(new[] { "Validated", "Text", "Before", "After" }, Changed.Select(c => (IReadOnlyList<string>)new[] { c.Validated ? "yes" : "", c.Key, c.Before, c.Now }).ToList());

    /// <summary>How many of the lines that change were a person's.</summary>
    public int ValidatedChanged => Changed.Count(c => c.Validated);

    /// <summary>
    /// WHAT APPLY CHANGES, so that nobody reads ten thousand lines to know (user, 2026-11-24: « comment je sais si le résultat est probant sans avoir à relire 10000 lignes ? »).
    /// A line is compared by what the player READS: a sentence citing a term shows the term's words (<see cref="LinkEditing.Show"/>), so a line that only gained a link
    /// is not a change. Null when either file cannot be read (said by the reader's refusal).
    /// </summary>
    /// <param name="mine">The game's file as it is now.</param>
    /// <param name="applied">The file Apply would write (<see cref="Install.SmartCompletion.Of"/>).</param>
    public static OptimizationChanges? Of(string mine, string applied)
    {
        var before = OptimizationFile.Read(mine).Input;
        var after = OptimizationFile.Read(applied).Input;
        if (before is null || after is null) return null;

        var was = Shown(before);
        var now = Shown(after);
        var persons = before.Given;
        var changed = new List<ChangedLine>();
        int added = 0;
        foreach (var (key, text) in now)
        {
            if (!was.TryGetValue(key, out var old)) { added++; continue; }
            if (!string.Equals(old, text, StringComparison.Ordinal)) changed.Add(new ChangedLine(key, old, text, persons.ContainsKey(key)));
        }
        int takenOut = was.Keys.Count(k => !now.ContainsKey(k));
        // a person's line taken out is listed too, with what a template of the file now shows for it: their work is read before anything else
        var templates = after.Lines.Where(p => p.Key.Contains(TemplateDeduction.Slot, StringComparison.Ordinal) && !string.IsNullOrEmpty(p.Value.Value)).ToList();
        foreach (var (key, old) in was)
        {
            if (now.ContainsKey(key) || !persons.ContainsKey(key)) continue;
            string? shown = null;
            foreach (var (frame, line) in templates)
            {
                int at = frame.IndexOf(TemplateDeduction.Slot, StringComparison.Ordinal);
                string start = frame.Substring(0, at), end = frame.Substring(at + TemplateDeduction.Slot.Length);
                if (key.Length <= start.Length + end.Length || !key.StartsWith(start, StringComparison.Ordinal) || !key.EndsWith(end, StringComparison.Ordinal)) continue;
                if (now.TryGetValue(key.Substring(start.Length, key.Length - start.Length - end.Length), out var hole)) { shown = line.Value!.Replace(TemplateDeduction.Slot, hole, StringComparison.Ordinal); break; }
            }
            if (!string.Equals(shown, old, StringComparison.Ordinal)) changed.Add(new ChangedLine(key, old, shown ?? "(shown by a template)", true));
        }
        changed = changed.OrderByDescending(c => c.Validated).ToList();
        return new OptimizationChanges(changed, takenOut, added);
    }

    /// <summary>Each line's text as the player reads it, by key, in the file's order.</summary>
    private static Dictionary<string, string> Shown(OptimizationInput input)
    {
        var byKey = new Dictionary<string, TranslationLine>(StringComparer.Ordinal);
        foreach (var p in input.Lines) byKey[p.Key] = p.Value;
        TranslationLine? EntryOf(string key) => byKey.TryGetValue(key, out var line) ? line : null;
        var shown = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var (key, line) in input.Lines)
            shown[key] = string.IsNullOrEmpty(line.Value) ? "" : LinkEditing.Show(line, input.Format, EntryOf, Casing.UpperFirst!, Casing.LowerFirst!).Text;
        return shown;
    }
}
