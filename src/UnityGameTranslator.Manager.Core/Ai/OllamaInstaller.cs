using System.Diagnostics;
using UnityGameTranslator.Manager.Core.Api;
using UnityGameTranslator.Manager.Core.Catalog;
using UnityGameTranslator.Manager.Core.Diagnostics;
using UnityGameTranslator.Manager.Core.Install;
using UnityGameTranslator.Manager.Core.Model;
using UnityGameTranslator.Manager.Core.Platform;
using UnityGameTranslator.Manager.Core.Net;
using UnityGameTranslator.Common;

namespace UnityGameTranslator.Manager.Core.Ai;

/// <summary>
/// What we can offer on this machine, and at what cost — decided before anything is downloaded.
///
/// ⚠ <paramref name="Tag"/> is part of the offer, and that is the point: the checksum below belongs
/// to that release and to no other. Between pricing an install and accepting it there is a person
/// deciding, which can take a day — and Ollama publishes often. Looking the release up a second
/// time at install would fetch the NEW asset and check it against the OLD digest, refusing with
/// "checksum mismatch": an accusation of tampering where nothing but a release had happened.
/// </summary>
public sealed record OllamaOffer(
    bool CanInstall,
    string? AssetName,
    long? SizeBytes,
    string? Sha256,
    string? Refusal,
    string? Tag = null)
{
    public string SizeText => SizeBytes is { } bytes
        ? $"{bytes / 1024.0 / 1024 / 1024:F1} GB"
        : "unknown size";
}

/// <summary>
/// Installs Ollama the normal way, or does not install at all.
///
/// Route A of the decision tree (§8.1): the official installer, run silently. It is per-user, needs
/// no administrator, puts Ollama in PATH and leaves it updated by Ollama itself. The alternative
/// considered — unpacking a private copy somewhere of our own — was rejected: it would give
/// someone a server only we know about, that we would then have to maintain, and that would be
/// useless to them anywhere else.
///
/// Two rules this class does not bend:
///
/// 1. **A checksum is mandatory here.** Elsewhere in this tool a missing hash is reported and the
///    install proceeds, because refusing would block projects that publish none. Not here: this
///    downloads an executable and runs it silently, with the user's own rights. Without a hash we
///    do not run anything — we send them to the official download page instead. Ollama publishes
///    a digest for every release asset, so this costs nothing in practice, and it means a
///    compromised mirror or a corrupted transfer cannot end in code execution.
///
/// 2. **We never touch an existing install.** Callers must have checked OllamaProbe first. This
///    class does not verify it a second time, but installing over a working Ollama is exactly the
///    thing the user asked us never to do.
/// </summary>
public sealed class OllamaInstaller
{
    private const string Repository = DownloadOrigins.OllamaRepository;

    private readonly IPlatform _platform;
    private readonly GitHubAssets _assets;
    private readonly HttpClient _http;

    public OllamaInstaller(IPlatform platform, HttpClient? http = null)
    {
        _platform = platform;
        _http = http ?? Http.Create(TimeSpan.FromMinutes(30));
        _assets = new GitHubAssets(_http);
    }

    /// <summary>Bytes downloaded so far, and the total when the server states one.</summary>
    public event Action<long, long?>? Progress;

    /// <summary>
    /// The asset for this machine, or null when we have nothing to offer.
    ///
    /// ⚠ Linux is deliberately not automated. The official route asks for sudo, and on a Steam Deck
    /// the system partition is read-only — an unattended install there would either fail halfway or
    /// break an immutable system to place a translation helper. Someone on Linux gets the official
    /// command and installs it themselves, which they are far better placed to do than we are.
    /// </summary>
    private string? AssetFor() => _platform.OsId switch
    {
        // One installer covers x64 and ARM64 alike: their setup script picks the right binary
        // through IsArm64(). Refusing ARM64 here, as a first version did, turned a supported
        // machine away for nothing.
        "windows" => _platform.HostArchitecture is GameArchitecture.X64 or GameArchitecture.Arm64
            ? "OllamaSetup.exe"
            : null,
        // The application itself, signed by Ollama, for Intel and Apple processors alike (user's choice, 2026-12-08:
        // install on macOS as on Windows). No password is needed to place it; the one Ollama asks for at its first
        // launch, to put its command in /usr/local/bin, is its own question to the person.
        "macos" => "Ollama-darwin.zip",
        _ => null,
    };

    /// <summary>
    /// What is on offer, priced. Nothing is downloaded here — a gigabyte-and-a-half download must
    /// be announced before it starts, not discovered while it runs.
    /// </summary>
    public async Task<OllamaOffer> PrepareAsync(CancellationToken ct = default)
    {
        var asset = AssetFor();
        if (asset is null)
        {
            return new OllamaOffer(false, null, null, null, _platform.OsId == "windows"
                ? "Ollama does not publish an installer for this processor architecture."
                : "On this system, install Ollama with its official script (it asks for your "
                  + "password): curl -fsSL https://ollama.com/install.sh | sh");
        }

        var release = await LatestReleaseAsync(ct).ConfigureAwait(false);
        if (release is null)
        {
            return new OllamaOffer(false, asset, null, null,
                "Could not reach GitHub to check the current Ollama release.");
        }

        var (tag, sizes) = release.Value;
        var digests = await _assets.GetDigestsAsync(Repository, tag, ct).ConfigureAwait(false);

        // Kept apart from "none published": the line above it already uses these words for the
        // same failure, and blaming Ollama for GitHub's silence was untrue.
        if (digests is null)
        {
            return new OllamaOffer(false, asset, sizes.GetValueOrDefault(asset), null,
                "Could not reach GitHub to read the installer's checksum, so it cannot be verified. "
                + "Install Ollama from ollama.com instead.");
        }

        if (!digests.TryGetValue(asset, out var sha))
        {
            return new OllamaOffer(false, asset, sizes.GetValueOrDefault(asset), null,
                "Ollama did not publish a checksum for this installer, so it cannot be verified. "
                + "Install Ollama from ollama.com instead.");
        }

        return new OllamaOffer(true, asset, sizes.GetValueOrDefault(asset), sha, null, tag);
    }

    /// <summary>
    /// Downloads the verified installer and runs it silently, then waits for the server.
    ///
    /// /VERYSILENT belongs to Inno Setup, which is what Ollama ships. No /DIR is passed: the
    /// default location is the one every Ollama guide, and Ollama's own updater, expects.
    /// </summary>
    public async Task<string?> InstallAsync(OllamaOffer offer, CancellationToken ct = default)
    {
        if (!offer.CanInstall || offer.AssetName is null || offer.Sha256 is null || offer.Tag is null)
            return offer.Refusal ?? "Nothing to install.";

        var staging = Path.Combine(_platform.UserDataDirectory, "staging");
        Directory.CreateDirectory(staging);
        var target = Path.Combine(staging, offer.AssetName);

        try
        {
            // The tag the checksum was taken from, never a fresh lookup — see OllamaOffer.
            var url = GitHubAssets.BuildUrl(Repository, offer.Tag, offer.AssetName);
            await DownloadAsync(url, target, offer.SizeBytes, ct).ConfigureAwait(false);

            var actual = FileOperations.HashFile(target);
            if (!string.Equals(actual, offer.Sha256, StringComparison.OrdinalIgnoreCase))
            {
                TryDelete(target);
                return $"Checksum mismatch (expected {offer.Sha256}, got {actual}). "
                     + "The file was deleted and nothing was run.";
            }

            if (_platform.OsId == "macos")
            {
                if (PlaceMacApp(target) is { } refused) return refused;
            }
            else
            {
                var start = new ProcessStartInfo
                {
                    FileName = target,
                    UseShellExecute = false,
                    CreateNoWindow = true,
                };
                start.ArgumentList.Add("/VERYSILENT");

                using var process = Process.Start(start);
                if (process is null) return "The installer would not start.";

                await process.WaitForExitAsync(ct).ConfigureAwait(false);
                if (process.ExitCode != 0)
                    return $"The Ollama installer stopped with code {process.ExitCode}.";
            }
        }
        catch (Exception ex)
        {
            // ⚠ Sanitised: this text is shown to be copied into a public issue, and the staging
            // folder it will name sits under the user's home. Sanitize.Text is the whole privacy
            // surface of a tool that collects nothing.
            return $"{ex.GetType().Name}: {Sanitize.Text(ex.Message)}";
        }
        finally
        {
            TryDelete(target);
        }

        // The installer starts the server itself; give it a moment rather than declaring failure
        // on a machine that is simply slower than ours.
        var probe = new AiServerProbe();
        for (var attempt = 0; attempt < 30; attempt++)
        {
            await Task.Delay(1000, ct).ConfigureAwait(false);
            if (await probe.ListModelsAsync(Endpoints.OllamaDefault, ct).ConfigureAwait(false) is not null)
                return null;
        }

        return _platform.OsId == "macos"
            ? "Ollama is installed but does not answer yet. Open it from Applications."
            : "Ollama is installed but does not answer yet. Start it from the Start menu.";
    }

    /// <summary>
    /// Unpacks the verified Ollama.app into Applications and opens it; null when done, else what stopped it.
    ///
    /// ⚠ With macOS's own <c>ditto</c>, never ZipFile: an application bundle holds symbolic links, permissions and a
    /// code signature over all of it, which a plain unzip loses — and macOS then refuses to open the app as damaged.
    /// The system's Applications folder when the person may write there (an administrator account), else their own:
    /// no password is ever asked for. Opening it is what starts its server and puts its icon in the menu bar.
    /// </summary>
    private static string? PlaceMacApp(string zip)
    {
        var system = "/Applications";
        var folder = CanWrite(system)
            ? system
            : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Applications");
        var bundle = Path.Combine(folder, "Ollama.app");

        // Never over an existing one (rule 2 above): the probe found nothing, so something there is not ours to replace
        if (Directory.Exists(bundle))
            return $"{Sanitize.Path(bundle)} already exists. Open it from Applications.";

        Directory.CreateDirectory(folder);
        if (!Commands.Run("/usr/bin/ditto", new[] { "-x", "-k", zip, folder }))
            return $"Ollama could not be unpacked into {Sanitize.Path(folder)}. Details in the journal.";
        if (!Commands.Run("/usr/bin/open", new[] { bundle }))
            return $"Ollama was placed in {Sanitize.Path(folder)} but would not open. Open it from Applications.";
        return null;
    }

    /// <summary>Whether this process may create something in <paramref name="folder"/>: asked of the folder itself, by trying.</summary>
    private static bool CanWrite(string folder)
    {
        var probe = Path.Combine(folder, $".ugt-write-{Environment.ProcessId}");
        try
        {
            Directory.CreateDirectory(probe);
            Directory.Delete(probe);
            return true;
        }
        catch (Exception ex) when (Reading.WriteFailed(ex))
        {
            Journal.Note("OllamaInstaller.CanWrite", $"{Sanitize.Path(folder)}: {ex.GetType().Name} — Ollama goes in the person's own Applications folder");
            return false;
        }
    }

    /// <summary>Tag and asset sizes of the current release.</summary>
    private async Task<(string Tag, Dictionary<string, long> Sizes)?> LatestReleaseAsync(
        CancellationToken ct)
    {
        try
        {
            var json = await _http
                .GetStringAsync($"https://api.github.com/repos/{Repository}/releases/latest", ct)
                .ConfigureAwait(false);

            using var document = System.Text.Json.JsonDocument.Parse(json);
            var tag = document.RootElement.GetProperty("tag_name").GetString();
            if (tag is null) return null;

            var sizes = new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase);
            if (document.RootElement.TryGetProperty("assets", out var assets))
            {
                foreach (var asset in assets.EnumerateArray())
                {
                    var name = asset.TryGetProperty("name", out var n) ? n.GetString() : null;
                    if (name is not null && asset.TryGetProperty("size", out var s))
                        sizes[name] = s.GetInt64();
                }
            }

            return (tag, sizes);
        }
        // The caller says "Could not reach GitHub"; the journal says how. A cancellation the
        // caller asked for goes on.
        catch (Exception ex) when (ex is HttpRequestException or System.Text.Json.JsonException
                                       or KeyNotFoundException or InvalidOperationException or FormatException
                                   || (ex is TaskCanceledException && !ct.IsCancellationRequested))
        {
            Faults.Say("OllamaInstaller.LatestReleaseAsync", ex);
            return null;
        }
    }

    // Through the one download path, so the address, the landing host and the size the publisher
    // stated are checked like every other file — and this one is executed afterwards, which makes
    // it the one that matters most.
    private Task DownloadAsync(string url, string destination, long? declaredBytes, CancellationToken ct) =>
        Download.ToFileAsync(_http, url, destination, declaredBytes,
                             (done, total) => Progress?.Invoke(done, total), ct);

    private static void TryDelete(string path)
    {
        // Staging cleanup is best effort — and an installer left behind in the temp folder is said.
        try { if (File.Exists(path)) File.Delete(path); }
        catch (Exception ex) when (Reading.WriteFailed(ex)) { Faults.Say("OllamaInstaller.TryDelete", ex, Sanitize.Path(path)); }
    }
}
