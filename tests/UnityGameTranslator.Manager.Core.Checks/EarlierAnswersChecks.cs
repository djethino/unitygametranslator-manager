using UnityGameTranslator.Manager.Core.Extraction;

namespace UnityGameTranslator.Manager.Core.Checks;

/// <summary>What the names are measured on: the answers an earlier pass gave, when there are some, else this pass's. Every text here is invented.</summary>
internal static class EarlierAnswersChecks
{
    public static void NamesAreMeasuredOnEarlierAnswers()
    {
        Program.Section("Names: measured on what an earlier pass answered, as the prototype's second launch does");

        var keys = new[] { "Red Door", "Open the Red Door", "The Red Door is shut", "Paint the Red Door" };
        // this pass: the sentences write « porte rouge », as the name does: nothing is odd
        string Said(string line) => line == "Red Door" ? "Porte rouge" : line.Replace("Open the Red Door", "Ouvrez la porte rouge").Replace("The Red Door is shut", "La porte rouge est fermée").Replace("Paint the Red Door", "Peignez la porte rouge");
        var asked = new List<string>();
        string? Ask(string line, string? note) { if (note != null && note.StartsWith("This text is a name", StringComparison.Ordinal)) asked.Add(line); return Said(line); }

        MainPass.Run(keys, "French", Array.Empty<string>(), _ => null, Ask, (term, note) => null, (name, text) => null);
        Program.Check(asked.Count == 0, "with no earlier answer the pass measures the names on its own: nothing is odd, the name is not asked again", string.Join(",", asked));

        // an earlier pass wrote « porte écarlate » in every sentence: the name is the odd one of THOSE lines, and is asked again with how they write it
        string? Earlier(string line) => line == "Red Door" ? "Porte rouge" : line == "Open the Red Door" ? "Ouvrez la porte écarlate" : line == "The Red Door is shut" ? "La porte écarlate est fermée" : line == "Paint the Red Door" ? "Peignez la porte écarlate" : null;
        asked.Clear();
        MainPass.Run(keys, "French", Array.Empty<string>(), Earlier, Ask, (term, note) => null, (name, text) => null);
        Program.Check(asked.SequenceEqual(new[] { "Red Door" }), "with the earlier answers the name is measured against how THEY write it, and asked again", string.Join(",", asked));
    }
}
