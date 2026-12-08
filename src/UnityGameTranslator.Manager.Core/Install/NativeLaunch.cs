using UnityGameTranslator.Manager.Core.Detection;
using UnityGameTranslator.Manager.Core.Model;

namespace UnityGameTranslator.Manager.Core.Install;

/// <summary>
/// How a loader is started in a NATIVE Linux or macOS game — the counterpart of Proton's DLL override.
///
/// 🔴 **Nothing loads a loader into a native game by itself** (Bazzite VM, 2026-09-28). On Windows
/// and under Wine the game picks up a DLL placed beside it; on Linux and macOS it must be started
/// through a preload — BepInEx ships <c>run_bepinex.sh</c>, MelonLoader a library for
/// <c>LD_PRELOAD</c> / <c>DYLD_INSERT_LIBRARIES</c>. The install used to end on "is ready" with
/// neither said.
///
/// 🔴 **A start file, not a launch option** (user, same day: "a Bazzite or Steam Deck user is not
/// an advanced user"). The game's executable is renamed and a small script takes its name: every
/// launcher — Steam, Heroic, a desktop shortcut, Finder — starts the script, which starts the game
/// through the loader. Measured on Linux: Unity finds <c>&lt;name&gt;_Data</c> from the renamed file
/// (it drops the last extension), BepInEx and UGT Mod load, nothing typed anywhere.
///
/// 🍎 **On macOS the start file goes INSIDE the bundle**, in place of the binary its Info.plist
/// names (MacBundle). It has to: Steam opens a .app through LaunchServices, which does not pass
/// <c>DYLD_INSERT_LIBRARIES</c> on (MelonLoader's own launch script says so), so the preload must be
/// set by whatever LaunchServices starts. ⚠ To prove on a real Mac (analyse/manager-macos.md):
/// the bundle's signature seal no longer matches once it is changed.
///
/// So a start file is named by its path RELATIVE TO THE GAME'S FOLDER: <c>Game.x86_64</c> on
/// Linux, <c>Game.app/Contents/MacOS/Game</c> on macOS — what the receipt records, and all that
/// removing or repairing it needs.
///
/// ⚠ **A game update or Steam's "Verify files" puts the real executable back** over the script.
/// The game then runs without the mod, beside a stale <c>.ugt</c>; <see cref="IsBroken"/> says so,
/// and the next install or update redoes it (<see cref="Install"/> takes the new executable).
///
/// ⚠ Behaviour, not data: decided here, where a release decides it, rather than in the catalogue
/// every installation fetches.
/// </summary>
public static class NativeLaunch
{
    public const string BepInExScript = "run_bepinex.sh";

    /// <summary>MelonLoader's own launch script on macOS, given in <see cref="Advice"/>.</summary>
    private const string MelonMacScript = "melonloader-launch.sh";

    /// <summary>The line that makes a start file ours — the only file uninstall will delete by that name.</summary>
    public const string Marker = "# UnityGameTranslator Manager: starts the game through its mod loader.";

    private const string MovedExtension = ".ugt";

    /// <summary>MelonLoader 0.7 and later, then the name 0.6 used.</summary>
    private static readonly string[] MelonPreloads = ["MelonLoader.Bootstrap.so", "libversion.so"];

    private const string MelonMacPreload = "MelonLoader.Bootstrap.dylib";

    /// <summary>True when this game on this system needs a loader started for it.</summary>
    public static bool Applies(GameInstall game, string osId) =>
        osId is "linux" or "macos" && !game.IsWindowsBuild;

    private static bool IsBepInEx(LoaderDescriptor loader) =>
        loader.Id.StartsWith("bepinex", StringComparison.OrdinalIgnoreCase);

    private static bool IsMelonLoader(LoaderDescriptor loader) =>
        loader.Id.StartsWith("melonloader", StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// The name the game's executable takes on Linux: its stem and <c>.ugt</c>. Unity looks for its
    /// data folder under the executable's name without the last extension, so the stem is kept.
    /// </summary>
    public static string MovedName(string executableName) =>
        Path.GetFileNameWithoutExtension(executableName) + MovedExtension;

    /// <summary>
    /// Where the start file goes, relative to the game's folder — the executable itself on Linux,
    /// the binary inside the bundle on macOS. Null when it cannot be told. Always written with '/':
    /// it ends up in a shell script.
    /// </summary>
    public static string? StartFileOf(GameInstall game)
    {
        if (game.ExecutablePath is not { Length: > 0 } executable) return null;
        if (!MacBundle.IsBundleName(executable)) return Path.GetFileName(executable);

        return MacBundle.ExecutableName(executable) is { } binary
            ? $"{Path.GetFileName(executable)}/Contents/MacOS/{binary}"
            : null;
    }

    /// <summary>
    /// The name the game's own executable takes, beside the start file. Inside a bundle the whole
    /// name is kept and <c>.ugt</c> added: Unity finds its data there by the bundle, not by the
    /// name, and the process then reads "Tap Ninja.ugt" — whose stem is still the game's binary,
    /// which is how RunningGames recognises it.
    /// </summary>
    public static string MovedPathOf(string startFile)
    {
        if (InsideBundle(startFile)) return startFile + MovedExtension;

        var folder = Path.GetDirectoryName(startFile) ?? "";
        return folder.Length == 0 ? MovedName(startFile) : folder + "/" + MovedName(Path.GetFileName(startFile));
    }

    private static bool InsideBundle(string startFile) =>
        startFile.Split('/', '\\')[0] is var first && MacBundle.IsBundleName(first);

    /// <summary>
    /// The game's own binary in a bundle, looking past the start file when ours stands in its
    /// place: what the game runs as is read there, not in a shell script. Measured 2026-10-26 —
    /// read through the start file, both installed games came back "Could not read 32-bit or
    /// 64-bit" and were refused by their own install.
    /// </summary>
    public static string GameBinaryOf(string bundleBinary) =>
        IsOurStartFile(bundleBinary) && File.Exists(bundleBinary + MovedExtension) ? bundleBinary + MovedExtension : bundleBinary;

    /// <summary>Whether this game's start file is in place now — read from the files.</summary>
    public static bool IsInPlace(GameInstall game) =>
        StartFileOf(game) is { } startFile && IsOurStartFile(Path.Combine(game.Path, startFile));

    /// <summary>
    /// Readies the extracted loader BEFORE it is copied: BepInEx's script is given the game's
    /// renamed executable, so starting the script by hand works too.
    ///
    /// ⚠ Before the copy on purpose: the receipt records each file's hash as copied, and
    /// uninstall keeps a file whose hash no longer matches, taking it for the person's own edit.
    /// </summary>
    /// <param name="assetArch">The architecture of the archive installed ("x64", "universal"…): under Rosetta it is
    /// what the game must run as, not the slice the system would pick.</param>
    public static void PrepareExtracted(string extractedRoot, LoaderDescriptor loader, GameInstall game, string assetArch)
    {
        if (!IsBepInEx(loader)) return;

        var script = Path.Combine(extractedRoot, BepInExScript);
        if (!File.Exists(script) || StartFileOf(game) is not { } startFile) return;

        var text = File.ReadAllText(script);
        const string empty = "executable_name=\"\"";
        var index = text.IndexOf(empty, StringComparison.Ordinal);
        if (index < 0) return;

        var named = $"executable_name=\"{MovedPathOf(startFile)}\"";
        text = text.Substring(0, index) + named + text.Substring(index + empty.Length);

        if (InsideBundle(startFile))
            text = WithArchPreference(text, RunsUnderRosetta(game, assetArch) ? GameArchitecture.X64 : game.Architecture);

        File.WriteAllText(script, text);
    }

    /// <summary>
    /// 🍎 Whether the loader's start path can make macOS run the game's x86_64 slice: BepInEx's script starts the
    /// game through <c>arch</c> with a preference (<see cref="WithArchPreference"/>). MelonLoader's start file sets a
    /// preload and execs the binary, which then runs as the system picks — not this.
    /// </summary>
    public static bool CanStartAsX64(LoaderDescriptor loader) => IsBepInEx(loader);

    /// <summary>
    /// 🍎 Whether a loader archive of <paramref name="assetArch"/> means running this game through Rosetta: an Apple
    /// Silicon machine (the system picks arm64), a game that also holds an x86_64 slice, and an Intel-only archive.
    ///
    /// ⚠ BepInEx 6 publishes its macOS builds for Intel only (be.793, 2026-12-08), Mono and IL2CPP alike. Untested on a
    /// real Apple Silicon Mac when written: the Rosetta path is what such a Mac would take, and nothing else would load.
    /// </summary>
    public static bool RunsUnderRosetta(GameInstall game, string assetArch) =>
        assetArch == "x64" && game.Architecture == GameArchitecture.Arm64 && game.MacSlices.Contains(GameArchitecture.X64);

    /// <summary>
    /// 🍎 BepInEx's macOS script (from 5.4.23.6) always starts the game through `arch`, with
    /// <c>archpreference="arm64,x86_64"</c> — which stopped on an Intel Mac with "arch: Unknown
    /// architecture: arm64", the game then running without its loader (2026-10-26). The script asks
    /// for this line to be set; it is set to the slice the game was found to run as
    /// (<see cref="Detection.MachOFile.RunsAs"/>), the same answer that chose the loader's build.
    /// Left as shipped when that slice is not known, or is arm64 (the shipped default leads with it).
    /// </summary>
    public static string WithArchPreference(string script, GameArchitecture runsAs)
    {
        if (runsAs != GameArchitecture.X64) return script;

        const string key = "archpreference=\"";
        var at = script.IndexOf("\n" + key, StringComparison.Ordinal);
        if (at < 0) return script;

        var start = at + 1 + key.Length;
        var end = script.IndexOf('"', start);
        return end < 0 ? script : script.Substring(0, start) + "x86_64" + script.Substring(end);
    }

    /// <summary>
    /// After the copy: the loader's scripts made executable. A zip written on Windows carries no
    /// mode, so they land as text files the shell refuses to run.
    /// </summary>
    public static void MakeExecutables(string gameRoot, LoaderDescriptor loader)
    {
        if (OperatingSystem.IsWindows()) return;

        var script = IsBepInEx(loader) ? BepInExScript : IsMelonLoader(loader) ? MelonMacScript : null;
        if (script is null) return;

        var path = Path.Combine(gameRoot, script);
        if (File.Exists(path)) MakeExecutable(path);
    }

    /// <summary>
    /// Puts the start file in place, or back in place after a game update, and returns what the
    /// receipt records. Null when this loader or game gives nothing to start through — the
    /// summary then gives the launch option (<see cref="Advice"/>).
    /// </summary>
    public static ReceiptStartFile? Install(GameInstall game, LoaderDescriptor loader, ReceiptStartFile? existing)
    {
        if (!IsBepInEx(loader) && !IsMelonLoader(loader)) return null;

        var name = existing?.Executable ?? StartFileOf(game);
        if (string.IsNullOrEmpty(name)) return null;

        var moved = existing?.MovedTo ?? MovedPathOf(name);
        var executable = Path.Combine(game.Path, name);
        var movedPath = Path.Combine(game.Path, moved);

        // The game's own file where the start file should be: the first install, or an update
        // that put it back. Either way it is the current game, and it replaces a stale copy.
        // ⚠ Only a native program (ELF, Mach-O): anything else there is not the game Unity built,
        // and renaming it could leave a game that no longer starts. The launch option is given instead.
        if (File.Exists(executable) && !IsOurStartFile(executable))
        {
            if (!IsNativeProgram(executable)) return null;
            File.Move(executable, movedPath, overwrite: true);
        }

        if (!File.Exists(movedPath)) return null;

        var temporary = executable + ".ugt-tmp";
        File.WriteAllText(temporary, Script(game, loader, moved));
        MakeExecutable(temporary);
        File.Move(temporary, executable, overwrite: true);

        return new ReceiptStartFile { Executable = name, MovedTo = moved };
    }

    /// <summary>
    /// Puts the game's executable back under its own name. After a game update the executable is
    /// already the real one and only the stale copy goes.
    /// </summary>
    public static void Remove(string gameRoot, ReceiptStartFile recorded, ICollection<string> removed)
    {
        var executable = Path.Combine(gameRoot, recorded.Executable);
        var movedPath = Path.Combine(gameRoot, recorded.MovedTo);

        if (IsOurStartFile(executable))
        {
            if (!File.Exists(movedPath)) return; // nothing to put back: keep what still starts something

            File.Delete(executable);
            File.Move(movedPath, executable);
            removed.Add($"the start file in place of {recorded.Executable} (the game's own is back)");
        }
        else if (File.Exists(executable) && File.Exists(movedPath))
        {
            File.Delete(movedPath);
            removed.Add($"{recorded.MovedTo} (an old copy of the game's executable)");
        }
    }

    /// <summary>True when the game's executable came back over the start file — a game update, or Steam's "Verify files".</summary>
    public static bool IsBroken(string gameRoot, ReceiptStartFile recorded)
    {
        var executable = Path.Combine(gameRoot, recorded.Executable);
        return File.Exists(executable) && !IsOurStartFile(executable);
    }

    /// <summary>A Linux program (ELF) or a macOS one (Mach-O, single or universal).</summary>
    private static bool IsNativeProgram(string path)
    {
        try
        {
            using (var file = File.OpenRead(path))
            {
                Span<byte> magic = stackalloc byte[4];
                if (file.Read(magic) == 4 && magic[0] == 0x7F && magic[1] == (byte)'E'
                    && magic[2] == (byte)'L' && magic[3] == (byte)'F')
                    return true;
            }
            return MachOFile.ReadArchitectures(path).Count > 0;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // Not known to be a native executable: no start file is put in front of it — said.
            Faults.Say("NativeLaunch.IsNativeProgram", e, Sanitize.Path(path));
            return false;
        }
    }

    public static bool IsOurStartFile(string path)
    {
        try
        {
            var info = new FileInfo(path);
            return info.Exists && info.Length < 4096 && File.ReadAllText(path).Contains(Marker, StringComparison.Ordinal);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // Not known to be ours: read as a game update having replaced it — said.
            Faults.Say("NativeLaunch.IsOurStartFile", e, Sanitize.Path(path));
            return false;
        }
    }

    /// <summary>
    /// The launch option, for when there is no start file (the executable could not be read).
    /// Reads the game folder for MelonLoader, whose preload library changed name between versions.
    ///
    /// 🍎 On macOS the script is named by its FULL path: Steam there does not resolve a relative
    /// one in launch options (MelonLoader's launch script says so).
    /// </summary>
    public static (string Where, string Setting)? Advice(GameInstall game, LoaderDescriptor loader)
    {
        var steam = game.SteamAppId is not null;
        var mac = game.ExecutablePath is { } bundle && MacBundle.IsBundleName(bundle);

        if (IsBepInEx(loader))
        {
            var script = mac ? $"\"{Path.Combine(game.Path, BepInExScript)}\"" : $"./{BepInExScript}";
            return steam
                ? ("Set this as the game's Steam launch options:", $"{script} %command%")
                : ($"Start the game with {BepInExScript}, in the game's folder:", $"./{BepInExScript}");
        }

        if (IsMelonLoader(loader) && mac)
        {
            var script = $"\"{Path.Combine(game.Path, MelonMacScript)}\"";
            return steam
                ? ("Set this as the game's Steam launch options:", $"{script} %command%")
                : ($"Start the game with {MelonMacScript}, in the game's folder:",
                   $"./{MelonMacScript} \"./{StartFileOf(game) ?? "Game.app"}\"");
        }

        if (IsMelonLoader(loader))
        {
            var variables = $"LD_LIBRARY_PATH=\"{game.Path}:$LD_LIBRARY_PATH\" LD_PRELOAD=\"{MelonPreload(game.Path)}:$LD_PRELOAD\"";

            return steam
                ? ("Set this as the game's Steam launch options:", variables + " %command%")
                : ("Start the game with these variables:",
                   variables + " ./" + Path.GetFileName(game.ExecutablePath ?? "game"));
        }

        return null;
    }

    private static string MelonPreload(string gameRoot) =>
        MelonPreloads.FirstOrDefault(name => File.Exists(Path.Combine(gameRoot, name))) ?? MelonPreloads[0];

    /// <summary>
    /// The start file. POSIX sh, LF, the game named in single quotes (a name may hold spaces), and
    /// everything relative to the game's folder, which the script moves into first — from inside the
    /// bundle on macOS, three levels down.
    ///
    /// Linux: MelonLoader's library is preloaded by NAME with the folder on the library path — a
    /// full path in LD_PRELOAD is ignored under secure execution (MelonLoader's own guidance).
    /// macOS: by full path, as MelonLoader's own launch script does.
    /// </summary>
    internal static string Script(GameInstall game, LoaderDescriptor loader, string moved)
    {
        var mac = InsideBundle(moved);
        var quoted = "'./" + moved.Replace("'", "'\\''") + "'";
        var lines = new List<string>
        {
            "#!/bin/sh",
            Marker,
            $"# The game itself is {moved}. Uninstalling the mod loader with UGT Manager puts it back.",
            mac
                ? "cd \"$(dirname \"$(readlink -f \"$0\")\")/../../..\" || exit 1"
                : "cd \"$(dirname \"$(readlink -f \"$0\")\")\" || exit 1",
        };

        // 🔴 The loader gone (deleted by hand, say), the game still starts — without the mod. A
        // start file that could leave a game unable to launch would be the one thing worse than
        // no mod at all.
        if (IsBepInEx(loader))
        {
            lines.Add($"[ -x ./{BepInExScript} ] || exec {quoted} \"$@\"");
            lines.Add($"exec ./{BepInExScript} {quoted} \"$@\"");
        }
        else if (mac)
        {
            lines.Add($"[ -f ./{MelonMacPreload} ] || exec {quoted} \"$@\"");
            lines.Add("export DYLD_LIBRARY_PATH=\"$PWD${DYLD_LIBRARY_PATH:+:$DYLD_LIBRARY_PATH}\"");
            lines.Add($"export DYLD_INSERT_LIBRARIES=\"$PWD/{MelonMacPreload}${{DYLD_INSERT_LIBRARIES:+:$DYLD_INSERT_LIBRARIES}}\"");
            lines.Add($"exec {quoted} \"$@\"");
        }
        else
        {
            var library = MelonPreload(game.Path);
            lines.Add($"[ -f ./{library} ] || exec {quoted} \"$@\"");
            lines.Add("export LD_LIBRARY_PATH=\"$PWD${LD_LIBRARY_PATH:+:$LD_LIBRARY_PATH}\"");
            lines.Add($"export LD_PRELOAD=\"{library}${{LD_PRELOAD:+:$LD_PRELOAD}}\"");
            lines.Add($"exec {quoted} \"$@\"");
        }

        return string.Join("\n", lines) + "\n";
    }

    private static void MakeExecutable(string path)
    {
        if (OperatingSystem.IsWindows()) return;
        File.SetUnixFileMode(path, File.GetUnixFileMode(path)
            | UnixFileMode.UserExecute | UnixFileMode.GroupExecute | UnixFileMode.OtherExecute);
    }
}
