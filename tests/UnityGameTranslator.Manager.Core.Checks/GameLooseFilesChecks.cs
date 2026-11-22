using System.IO.Compression;
using System.Text;
using UnityGameTranslator.Manager.Core.GameFiles;

namespace UnityGameTranslator.Manager.Core.Checks;

/// <summary>The files beside a game's data, read as text whatever their name: the content decides. Every file here is invented.</summary>
internal static class GameLooseFilesChecks
{
    public static void Reading()
    {
        Program.Section("Loose files: read as text whatever their name, a zip entry by entry, a bundle left to the data walk");

        string folder = Path.Combine(Path.GetTempPath(), "ugt-check-loose-" + Guid.NewGuid().ToString("N"));
        try
        {
            Directory.CreateDirectory(Path.Combine(folder, "sub"));
            File.WriteAllText(Path.Combine(folder, "story.dat"), "Once upon a time", new UTF8Encoding(false));   // no text extension: the content decides
            File.WriteAllText(Path.Combine(folder, "sub", "menu.json"), "{\"play\":\"Play\"}", new UTF8Encoding(false));
            File.WriteAllBytes(Path.Combine(folder, "blob.bin"), new byte[] { 0, 1, 2, 3, 255, 254, 0, 0, 9 });
            File.WriteAllBytes(Path.Combine(folder, "bundle.assets"), Encoding.ASCII.GetBytes("UnityFS\0rest of a bundle"));
            using (var zip = ZipFile.Open(Path.Combine(folder, "pack.zip"), ZipArchiveMode.Create))
            {
                var entry = zip.CreateEntry("dialogue/en.txt");
                using (var w = new StreamWriter(entry.Open(), new UTF8Encoding(false))) w.Write("Hello from a zip");
                zip.CreateEntry("empty/");
            }

            var read = GameLooseFiles.Read(folder, 1L << 30);
            var byId = read.Texts.ToDictionary(t => t.Id, t => t.Text, StringComparer.Ordinal);
            Program.Check(byId.GetValueOrDefault("file:story.dat") == "Once upon a time" && byId.GetValueOrDefault("file:sub/menu.json") == "{\"play\":\"Play\"}",
                "a file is a text when its content is one, whatever its name or extension; the id is its path under the folder, with `/`", string.Join(", ", byId.Keys));
            Program.Check(byId.GetValueOrDefault("zip:pack.zip/dialogue/en.txt") == "Hello from a zip" && !byId.Keys.Any(k => k.EndsWith("empty/", StringComparison.Ordinal)),
                "each entry of a zip is a text of its own (`zip:<path>/<entry>`); a folder entry is none", string.Join(", ", byId.Keys));
            Program.Check(!byId.ContainsKey("file:blob.bin") && !byId.ContainsKey("file:bundle.assets") && read.UnityFiles == 1
                          && read.Binaries.Any(b => b.Id == "file:blob.bin"),
                "a binary file is no text: it is handed to the peeling (TextDeciphering); a file that begins with `Unity` is left to the walk of the data folder, never read as text",
                $"unity {read.UnityFiles}, binaries {string.Join(",", read.Binaries.Select(b => b.Id))}");
            // a zip too big for the memory left is said, never read half silently
            var starved = GameLooseFiles.Read(folder, 3);
            Program.Check(starved.NotRead.Count > 0 && !starved.Texts.Any(t => t.Id.StartsWith("zip:", StringComparison.Ordinal)), "what the memory left cannot hold is said, not read", string.Join(" | ", starved.NotRead.Take(2)));
        }
        finally { Directory.Delete(folder, true); }
    }
}
