using System.Diagnostics;
using UnityGameTranslator.Manager.Core.Api;
using UnityGameTranslator.Manager.Core.Platform;
using UnityGameTranslator.Common;

namespace UnityGameTranslator.Manager.Core.Ai;

/// <summary>What we found, which decides what we are allowed to offer.</summary>
public enum OllamaState
{
    /// <summary>A server is answering. Nothing to install, nothing to start.</summary>
    Running,

    /// <summary>Installed but not answering. We offer to start it — we install nothing.</summary>
    InstalledButStopped,

    /// <summary>Nothing found. Only here may we offer to install.</summary>
    Absent,
}

public sealed record OllamaStatus(OllamaState State, string? ExecutablePath, string? Detail);

/// <summary>
/// What happened when we tried to start it, and what the user can do about it.
///
/// More than a boolean because "we cannot do this for you" is a legitimate outcome, not a
/// failure: starting a systemd service needs a password we must never ask for or work around. In
/// that case the exact command belongs on screen, which is worth more than a red message.
/// </summary>
public sealed record OllamaStartOutcome(
    bool Started,
    string? Command = null,
    string? HowToStop = null,
    string? Failure = null);

/// <summary>
/// Finds an existing Ollama before anything else is considered.
///
/// This exists to protect what the user already has. The decision was explicit: never touch an
/// existing Ollama install. So the order is not negotiable — answering server, then installed
/// binary, and only then "nothing here". Installing a second Ollama next to a working one would
/// give them two servers, two model folders, several gigabytes duplicated, and a support problem
/// they did not have before.
///
/// ⚠ We look for the binary, never for a registry entry or an uninstall key: someone can perfectly
/// well have unpacked Ollama by hand, and the standalone zip registers nothing at all.
/// </summary>
public sealed class OllamaProbe
{
    private readonly IPlatform _platform;

    public OllamaProbe(IPlatform platform) => _platform = platform;

    /// <summary>
    /// Where the executable lives, per OS. Ollama's Windows installer is per-user by design
    /// (a machine-wide install is broken upstream, ollama#7969), so LOCALAPPDATA comes first.
    /// </summary>
    private IEnumerable<string> CandidatePaths()
    {
        if (_platform.OsId == "windows")
        {
            var local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            yield return Path.Combine(local, "Programs", "Ollama", "ollama.exe");
            yield return Path.Combine(local, "Programs", "Ollama", "ollama app.exe");

            var programFiles = Environment.GetEnvironmentVariable("ProgramFiles");
            if (!string.IsNullOrEmpty(programFiles))
                yield return Path.Combine(programFiles, "Ollama", "ollama.exe");
        }
        else
        {
            // macOS: the application carries the command inside it, and the link it offers to put in /usr/local/bin is
            // the person's choice (it asks for their password) — someone who declined it still has Ollama
            if (_platform.OsId == "macos")
                foreach (var bundle in MacAppBundles())
                    yield return Path.Combine(bundle, "Contents", "Resources", "ollama");

            yield return "/usr/local/bin/ollama";
            yield return "/usr/bin/ollama";

            var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            yield return Path.Combine(home, ".local", "bin", "ollama");
            yield return Path.Combine(home, ".ollama", "bin", "ollama");
        }
    }

    /// <summary>
    /// Where Ollama.app can live on macOS: the system's Applications folder (where its own download puts it, and where the
    /// installer below puts it when that folder can be written), then the person's own (where the installer puts it otherwise).
    /// </summary>
    internal static IEnumerable<string> MacAppBundles()
    {
        yield return "/Applications/Ollama.app";
        yield return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Applications", "Ollama.app");
    }

    /// <summary>The executable name as it would appear in PATH.</summary>
    private string BinaryName => _platform.OsId == "windows" ? "ollama.exe" : "ollama";

    /// <summary>
    /// The path to an installed Ollama, or null.
    ///
    /// PATH is searched too, and last: someone who installed through a package manager, Homebrew
    /// or a distribution package will have it there and nowhere we could have guessed.
    /// </summary>
    public string? FindExecutable()
    {
        foreach (var candidate in CandidatePaths())
        {
            if (Present(candidate)) return candidate;
        }

        var path = Environment.GetEnvironmentVariable("PATH");
        if (string.IsNullOrEmpty(path)) return null;

        // A malformed PATH entry is simply not found: on .NET, Path.Combine no longer checks the
        // characters and File.Exists answers false for a path it cannot read — neither throws.
        foreach (var directory in path.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
        {
            var candidate = Path.Combine(directory.Trim(), BinaryName);
            if (Present(candidate)) return candidate;
        }

        return null;
    }

    /// <summary>
    /// A program that can be run: the file, or the file a link leads to. ⚠ File.Exists answers true for a link whose target is gone, and
    /// that is the ordinary state of a Mac where Ollama.app was put in the Trash: its /usr/local/bin/ollama link stays behind
    /// (measured on the macOS VM, 2026-12-08). Counted as installed, it was started, failed, and installing was never offered.
    /// </summary>
    public static bool Present(string path)
    {
        var file = new FileInfo(path);
        if (!file.Exists) return false;
        return file.LinkTarget is null || file.ResolveLinkTarget(returnFinalTarget: true)?.Exists == true;
    }

    /// <summary>
    /// The whole answer in one call: is something serving, is something installed, or neither.
    /// </summary>
    public async Task<OllamaStatus> InspectAsync(CancellationToken ct = default)
    {
        // Asked first and asked of the network, not of the disk: a server may be Ollama in a
        // container, on another port, or something else entirely that answers just as well. The
        // mod only ever needs an endpoint, so a working endpoint ends the question.
        var models = await new AiServerProbe()
            .ListModelsAsync(Endpoints.OllamaDefault, ct)
            .ConfigureAwait(false);

        if (models is not null)
        {
            return new OllamaStatus(OllamaState.Running, FindExecutable(),
                // The count alone: the one reader writes "Ollama is already serving (…)" around it,
                // and "(already serving 3 models)" inside that said it twice.
                Composition.Amount(models.Count, "model", "models"));
        }

        var executable = FindExecutable();
        return executable is not null
            ? new OllamaStatus(OllamaState.InstalledButStopped, executable, null)
            : new OllamaStatus(OllamaState.Absent, null, null);
    }

    /// <summary>
    /// The desktop application, on the systems that have one.
    ///
    /// On Windows this is what the official installer itself launches once it is done, and it is
    /// what puts the icon next to the clock. Starting the bare server instead leaves nothing to
    /// show for it: it outlives our own window and the only way left to stop it is the task
    /// manager, which is a poor trade for a tool meant to make this easy.
    ///
    /// On macOS it is Ollama.app, which puts its icon in the menu bar and starts the server itself.
    ///
    /// Linux has no such application at all — Ollama ships no GUI there.
    /// </summary>
    private string? FindDesktopApp()
    {
        if (_platform.OsId == "macos") return MacAppBundles().FirstOrDefault(Directory.Exists);
        if (_platform.OsId != "windows") return null;

        var binary = FindExecutable();
        var folder = binary is null ? null : Path.GetDirectoryName(binary);
        if (folder is null) return null;

        var app = Path.Combine(folder, "ollama app.exe");
        return File.Exists(app) ? app : null;
    }

    /// <summary>
    /// Whether the official Linux install is in charge here.
    ///
    /// It matters more than it looks. That install runs the server as its own "ollama" user with
    /// its own model folder (/usr/share/ollama/.ollama). Starting a second server as the logged-in
    /// user would fight it for port 11434 and read a different model folder — two servers, two
    /// libraries, and a problem that did not exist before we helped.
    /// </summary>
    private static bool HasSystemdService() =>
        File.Exists("/etc/systemd/system/ollama.service")
        || File.Exists("/usr/lib/systemd/system/ollama.service");

    /// <summary>
    /// Starts what is installed, the way that system expects, and says how to stop it again.
    ///
    /// No environment of our own is ever set: an OLLAMA_HOST or OLLAMA_MODELS from us would
    /// silently override the configuration we are trying not to disturb. The user's own settings
    /// apply, exactly as when they start it themselves.
    ///
    /// ⚠ Never bound to 0.0.0.0. A January 2026 Censys/SentinelOne survey found thousands of
    /// Ollama servers exposed on the open internet for precisely that reason. The default binding
    /// is local and we do not touch it.
    ///
    /// ⚠ Never with sudo. Where a password is needed we stop and show the command instead — a
    /// tool that asks for an administrator password to start a translation helper has no business
    /// being trusted with one.
    /// </summary>
    public async Task<OllamaStartOutcome> StartAsync(string executablePath,
                                                     CancellationToken ct = default)
    {
        string howToStop;

        if (_platform.OsId != "windows" && HasSystemdService())
        {
            // Tried without elevation on purpose: some systems allow it through polkit, and where
            // they do this simply works. Where they do not, the command goes on screen.
            // Ten seconds: without polkit's consent systemctl waits for an authentication agent
            // that never comes, and the command on screen is then the answer (Commands.Run).
            if (!Commands.Run("systemctl", new[] { "start", "ollama" }, TimeSpan.FromSeconds(10)))
            {
                return new OllamaStartOutcome(false,
                    Command: "sudo systemctl start ollama",
                    HowToStop: "sudo systemctl stop ollama");
            }

            howToStop = "sudo systemctl stop ollama";
        }
        else
        {
            var app = FindDesktopApp();
            var target = app ?? executablePath;

            howToStop = app is not null
                ? _platform.OsId == "macos"
                    ? "Click the Ollama icon in the menu bar and choose Quit Ollama."
                    : "Right-click the Ollama icon next to the clock and choose Quit."
                : _platform.OsId == "windows"
                    ? "End \"ollama.exe\" in Task Manager. It runs in the background with no icon."
                    : "Run \"pkill ollama\". It runs in the background.";

            try
            {
                // An application bundle is a folder, not a program: macOS opens it with « open », as a double-click would
                var bundle = app is not null && _platform.OsId == "macos";
                var start = new ProcessStartInfo
                {
                    FileName = bundle ? "open" : target,
                    UseShellExecute = false,
                    CreateNoWindow = true,
                };
                if (bundle) start.ArgumentList.Add(target);

                // The desktop app starts the server itself; only the bare binary needs telling.
                if (app is null) start.ArgumentList.Add("serve");

                using var process = Process.Start(start);
                if (process is null)
                    return new OllamaStartOutcome(false, Failure: "Ollama did not start.");
            }
            catch (Exception ex)
            {
                return new OllamaStartOutcome(false, Failure: $"{ex.GetType().Name}: {ex.Message}");
            }
        }

        // Loading takes a moment, and reporting failure too early would send someone installing a
        // second copy of something that was about to work.
        var probe = new AiServerProbe();
        for (var attempt = 0; attempt < 20; attempt++)
        {
            await Task.Delay(500, ct).ConfigureAwait(false);
            if (await probe.ListModelsAsync(Endpoints.OllamaDefault, ct).ConfigureAwait(false) is not null)
                return new OllamaStartOutcome(true, HowToStop: howToStop);
        }

        return new OllamaStartOutcome(false,
            Failure: "Ollama started but does not answer yet. Wait a moment, then click Find local AI.");
    }
}
