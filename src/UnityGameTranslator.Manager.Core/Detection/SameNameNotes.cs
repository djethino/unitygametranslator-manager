using UnityGameTranslator.Manager.Core.Model;

namespace UnityGameTranslator.Manager.Core.Detection;

/// <summary>
/// One line under the name of a game that shares it with another (user, 2026-11-15: « quand deux rangées ou plus portent le même nom affiché, une ligne discrète sous
/// le nom avec le dossier parent du jeu, et la boutique si elle diffère »). Two rows with one name and nothing else to tell them apart is an impasse: the list
/// cannot be read and the wrong game is opened. A name that is alone gets NO line.
/// <para>The line is the folder that holds the game; when two of the same name sit in the SAME folder it is the game's own path, the one thing that tells them apart.
/// The store is added only when the namesakes do not all come from the same one.</para>
/// </summary>
public static class SameNameNotes
{
    private static readonly char[] Separators = ['/', '\\'];

    public readonly record struct Entry(string Path, string ShownName, GameStore Store);

    /// <summary>The note of each game that has a namesake, by path (case-insensitive); a game with no namesake is not in it.</summary>
    public static Dictionary<string, string> Of(IEnumerable<Entry> games)
    {
        var notes = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var group in games.GroupBy(g => g.ShownName.Trim(), StringComparer.OrdinalIgnoreCase))
        {
            var members = group.ToList();
            if (members.Count < 2) continue;

            bool storesDiffer = members.Select(m => m.Store).Where(Named).Distinct().Count() > 1;
            foreach (var member in members)
            {
                string parent = ParentOf(member.Path);
                // the parent when it tells this game from the others; the game's whole path when another namesake sits in the same folder
                bool shared = members.Any(o => !SamePath(o.Path, member.Path) && string.Equals(ParentOf(o.Path), parent, StringComparison.OrdinalIgnoreCase));
                string where = shared ? member.Path.TrimEnd(Separators) : parent;
                notes[member.Path] = storesDiffer && Named(member.Store) ? $"{where} · {StoreName(member.Store)}" : where;
            }
        }
        return notes;
    }

    private static bool Named(GameStore store) => store is GameStore.Steam or GameStore.Epic or GameStore.Gog;
    private static string StoreName(GameStore store) => store switch { GameStore.Steam => "Steam", GameStore.Epic => "Epic Games", GameStore.Gog => "GOG", _ => "" };
    private static bool SamePath(string a, string b) => string.Equals(a.TrimEnd(Separators), b.TrimEnd(Separators), StringComparison.OrdinalIgnoreCase);

    private static string ParentOf(string path)
    {
        string trimmed = path.TrimEnd(Separators);
        int cut = trimmed.LastIndexOfAny(Separators);
        return cut <= 0 ? trimmed : trimmed[..cut];
    }
}
