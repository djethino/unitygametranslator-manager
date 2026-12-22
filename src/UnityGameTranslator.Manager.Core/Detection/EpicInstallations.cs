using System.Text.Json;
using UnityGameTranslator.Manager.Core.Diagnostics;

namespace UnityGameTranslator.Manager.Core.Detection;

/// <summary>
/// What Epic's launcher has installed, read from <c>installations.jsonl</c> — the launcher released in December 2026
/// writes that file and removes the older one's <c>*.item</c> manifests.
///
/// It is a log, not a list: one JSON object per line, the last line of an installation being the one that holds, and
/// <c>"deleted": true</c> taking it back. The first line describes the file itself.
///
/// ⚠ No name is read from here because there is none, and the launcher's catalogue cache is no source for one: its
/// titles are in the launcher's language, and a game's name is what the online search is made with.
/// </summary>
public static class EpicInstallations
{
    public const string FileName = "installations.jsonl";

    /// <param name="Folder">Where it is installed.</param>
    /// <param name="LaunchId">What <c>com.epicgames.launcher://apps/</c> starts, as the launcher's own shortcuts write it; null when a part is missing.</param>
    public sealed record Entry(string Folder, string? LaunchId);

    public static IReadOnlyList<Entry> Read(IEnumerable<string> lines)
    {
        var held = new Dictionary<string, Entry?>(StringComparer.Ordinal);

        foreach (var line in lines)
        {
            if (string.IsNullOrWhiteSpace(line)) continue;

            try
            {
                using var doc = JsonDocument.Parse(line);
                var record = doc.RootElement;

                string? Text(string name) =>
                    record.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String
                    && value.GetString() is { Length: > 0 } text ? text : null;

                if (Text("installationId") is not { } id) continue;

                // An add-on is installed inside the game it belongs to: not a game, and starting it starts nothing.
                var deleted = record.TryGetProperty("deleted", out var d) && d.ValueKind == JsonValueKind.True;
                if (deleted || Text("parentInstallationId") is not null || Text("dir") is not { } folder)
                {
                    held[id] = null;
                    continue;
                }

                held[id] = new Entry(folder,
                    Text("namespace") is { } ns && Text("itemId") is { } item && Text("artifactId") is { } artifact
                        ? $"{ns}:{item}:{artifact}" : null);
            }
            catch (Exception ex) when (Reading.Failed(ex))
            {
                // One line cut short — the launcher may be writing it — must not hide every other game.
                Faults.Say("EpicInstallations line", ex, FileName);
            }
        }

        return held.Values.OfType<Entry>().ToList();
    }
}
