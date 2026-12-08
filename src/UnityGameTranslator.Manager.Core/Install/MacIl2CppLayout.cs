using UnityGameTranslator.Manager.Core.Detection;
using UnityGameTranslator.Manager.Core.Model;

namespace UnityGameTranslator.Manager.Core.Install;

/// <summary>
/// 🍎 What BepInEx 6 IL2CPP needs in a native macOS game that its archive does not bring (VM, 2026-12-08,
/// analyse/manager-macos.md § « Suite — BepInEx 6 BE IL2CPP »). Each was found missing on a real game, one at a time:
///
/// | what | why |
/// |---|---|
/// | link <c>&lt;Process&gt;_Data</c> → <c>X.app/Contents/Resources/Data</c> | BepInEx (Paths.SetExecutablePath) looks for the data folder beside the bundle as <c>&lt;ProcessName&gt;_Data</c> or <c>Data</c>, never inside it: without it the game folder is "null" and nothing loads |
/// | link <c>GameAssembly.dylib</c> → <c>X.app/Contents/Frameworks/GameAssembly.dylib</c> | BepInEx and Il2CppInterop look for the game library at the root of the game folder |
/// | <c>[IL2CPP] ScanMethodRefs = false</c> in <c>BepInEx/config/BepInEx.cfg</c>, when GameAssembly is universal | Il2CppInterop's generator reads method offsets from the start of the file, not of the x86_64 slice, and stops with ArgumentOutOfRangeException (Il2CppInterop PR #289, open) |
/// | <c>[Logging] UnityLogListening = false</c> | BepInEx registers a type in IL2CPP for it BEFORE loading plugins, so before UGT Mod's MacInteropBridge gives Il2CppInterop the game's module: InjectorHelpers fails for good and the game stops (issue #206). Costs only Unity's own lines in BepInEx's log |
///
/// ⚠ ProcessName is the start script's target without its last extension: the game's binary moved to
/// <c>X.ugt</c> (NativeLaunch.MovedPathOf) gives "X".
///
/// 🔴 Recorded in the receipt and taken back with our loader. A path already there that is not our link is left
/// alone and not recorded; the configuration value is put back to what it was, or its line removed when there
/// was none.
/// </summary>
public static class MacIl2CppLayout
{
    public const string ConfigFile = "BepInEx/config/BepInEx.cfg";

    public static bool Applies(GameInstall game, LoaderDescriptor loader, string osId) =>
        osId == "macos" && !game.IsWindowsBuild && game.Runtime == UnityRuntime.Il2Cpp
        && loader.Id.Equals("bepinex6-il2cpp", StringComparison.OrdinalIgnoreCase)
        && game.ExecutablePath is { } bundle && MacBundle.IsBundleName(bundle);

    /// <summary>The links and the setting this game needs, as paths relative to the game folder. Pure.</summary>
    public static IReadOnlyList<ReceiptLink> LinksFor(string bundleName, string startFile)
    {
        var process = Path.GetFileNameWithoutExtension(Path.GetFileName(NativeLaunch.MovedPathOf(startFile)));
        return
        [
            new ReceiptLink { Path = process + "_Data", Target = $"{bundleName}/Contents/Resources/Data" },
            new ReceiptLink { Path = "GameAssembly.dylib", Target = $"{bundleName}/Contents/Frameworks/GameAssembly.dylib" },
        ];
    }

    /// <summary>The BepInEx.cfg keys this game needs, as (section, key, value). Pure.</summary>
    public static IReadOnlyList<(string Section, string Key, string Value)> SettingsFor(bool universalGameAssembly) =>
        universalGameAssembly
            ? [("Logging", "UnityLogListening", "false"), ("IL2CPP", "ScanMethodRefs", "false")]
            : [("Logging", "UnityLogListening", "false")];

    /// <summary>Puts what is missing in place and returns the record; links and settings already ours are kept.</summary>
    public static ReceiptMacLayout? Apply(GameInstall game, ReceiptMacLayout? existing)
    {
        if (game.ExecutablePath is not { } bundle || NativeLaunch.StartFileOf(game) is not { } startFile) return existing;

        var record = existing ?? new ReceiptMacLayout();

        foreach (var link in LinksFor(Path.GetFileName(bundle), startFile))
        {
            var path = Path.Combine(game.Path, link.Path);
            var target = Path.Combine(game.Path, link.Target);
            if (!Path.Exists(target)) continue;

            if (IsOurLink(path, link.Target))
            {
                if (!record.Links.Any(l => l.Path == link.Path)) record.Links.Add(link);
                continue;
            }
            // Somebody else's — a folder, a file, or a link (even a broken one) pointing elsewhere.
            if (Path.Exists(path) || new FileInfo(path).LinkTarget is not null) continue;

            // Relative: the game folder can move and keep working.
            File.CreateSymbolicLink(path, link.Target);
            record.Links.Add(link);
        }

        var gameAssembly = Path.Combine(game.Path, $"{Path.GetFileName(bundle)}/Contents/Frameworks/GameAssembly.dylib");
        var missing = SettingsFor(MachOFile.ReadArchitectures(gameAssembly).Count > 1)
            .Where(s => !record.Settings.Any(r => r.Section == s.Section && r.Key == s.Key))
            .ToList();
        if (missing.Count > 0)
        {
            var configPath = Path.Combine(game.Path, ConfigFile);
            var text = File.Exists(configPath) ? File.ReadAllText(configPath) : null;
            foreach (var (section, key, value) in missing)
            {
                (text, var previous) = SetValue(text, section, key, value);
                record.Settings.Add(new ReceiptSetting { Section = section, Key = key, Value = value, Previous = previous });
            }

            Directory.CreateDirectory(Path.GetDirectoryName(configPath)!);
            File.WriteAllText(configPath, text);
        }

        return record.Links.Count == 0 && record.Settings.Count == 0 ? null : record;
    }

    /// <summary>Takes back what the record holds. What can no longer be told ours is left, and said.</summary>
    public static void Remove(string gameRoot, ReceiptMacLayout recorded, ICollection<string> removed, ICollection<string> kept)
    {
        foreach (var link in recorded.Links)
        {
            var path = Path.Combine(gameRoot, link.Path);
            if (IsOurLink(path, link.Target))
            {
                File.Delete(path);
                removed.Add($"{link.Path} (link to {link.Target})");
            }
        }

        var configPath = Path.Combine(gameRoot, ConfigFile);
        if (recorded.Settings.Count == 0 || !File.Exists(configPath)) return;

        var text = File.ReadAllText(configPath);
        foreach (var setting in recorded.Settings)
        {
            if (ValueOf(text, setting.Section, setting.Key) is { } now && !now.Equals(setting.Value, StringComparison.OrdinalIgnoreCase))
            {
                kept.Add($"{ConfigFile} ({setting.Key} = {now}, changed since it was set)");
                continue;
            }

            text = setting.Previous is { } previous
                ? SetValue(text, setting.Section, setting.Key, previous).Text
                : RemoveKey(text, setting.Section, setting.Key);
            removed.Add($"{ConfigFile} ({setting.Key} setting)");
        }
        File.WriteAllText(configPath, text);
    }

    private static bool IsOurLink(string path, string target) =>
        new FileInfo(path) is { LinkTarget: { } linked } && linked.Replace('\\', '/') == target;

    // ── One key of an INI file ──────────────────────────────────────────────────────────────────
    //
    // ⚠ Not LoaderSearchPath's editor: that one adds to and removes from a LIST held by a key. This one sets a single
    // value and gives back the one it replaced. BepInEx writes `Key = value` with spaces, sections in brackets.

    /// <summary>The text with the key set, and the value it held before (null when absent). Pure.</summary>
    public static (string Text, string? Previous) SetValue(string? text, string section, string key, string value)
    {
        var newline = text is not null && text.Contains("\r\n", StringComparison.Ordinal) ? "\r\n" : "\n";
        var lines = (text ?? "").Replace("\r\n", "\n").Split('\n').ToList();
        if (text is null or "") lines.Clear();

        var (sectionLine, keyLine) = Find(lines, section, key);
        string? previous = null;

        if (keyLine is { } at)
        {
            previous = lines[at][(lines[at].IndexOf('=') + 1)..].Trim();
            lines[at] = $"{key} = {value}";
        }
        else if (sectionLine is { } header)
        {
            lines.Insert(header + 1, $"{key} = {value}");
        }
        else
        {
            if (lines.Count > 0 && lines[^1].Length > 0) lines.Add("");
            lines.Add($"[{section}]");
            lines.Add($"{key} = {value}");
            lines.Add("");
        }

        return (string.Join(newline, lines), previous);
    }

    /// <summary>The key's value, or null when absent. Pure.</summary>
    public static string? ValueOf(string text, string section, string key)
    {
        var lines = text.Replace("\r\n", "\n").Split('\n').ToList();
        return Find(lines, section, key).KeyLine is { } at ? lines[at][(lines[at].IndexOf('=') + 1)..].Trim() : null;
    }

    /// <summary>The text without the key's line. Pure.</summary>
    public static string RemoveKey(string text, string section, string key)
    {
        var newline = text.Contains("\r\n", StringComparison.Ordinal) ? "\r\n" : "\n";
        var lines = text.Replace("\r\n", "\n").Split('\n').ToList();
        if (Find(lines, section, key).KeyLine is not { } at) return text;
        lines.RemoveAt(at);
        return string.Join(newline, lines);
    }

    private static (int? SectionLine, int? KeyLine) Find(List<string> lines, string section, string key)
    {
        int? header = null;
        var inside = false;
        for (var i = 0; i < lines.Count; i++)
        {
            var line = lines[i].Trim();
            if (line.StartsWith('[') && line.EndsWith(']'))
            {
                inside = line[1..^1].Trim().Equals(section, StringComparison.OrdinalIgnoreCase);
                if (inside) header = i;
                continue;
            }
            if (!inside || line.StartsWith('#') || line.StartsWith(';')) continue;
            var equals = line.IndexOf('=');
            if (equals > 0 && line[..equals].Trim().Equals(key, StringComparison.OrdinalIgnoreCase)) return (header, i);
        }
        return (header, null);
    }
}
