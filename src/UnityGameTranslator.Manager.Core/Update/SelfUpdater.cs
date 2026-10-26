using UnityGameTranslator.Manager.Core.Detection;
using UnityGameTranslator.Manager.Core.Install;
using UnityGameTranslator.Manager.Core.Model;
using UnityGameTranslator.Manager.Core.Platform;
using UnityGameTranslator.Common;

namespace UnityGameTranslator.Manager.Core.Update;

/// <summary>What came back from looking, in the words the caller has to put on screen.</summary>
public enum SelfUpdateState
{
    /// <summary>Nothing newer on the chosen channel.</summary>
    UpToDate,

    /// <summary>A newer build exists and can be applied.</summary>
    Available,

    /// <summary>A newer build exists but publishes nothing for this system or architecture.</summary>
    NoBuildForThisSystem,

    /// <summary>A newer build exists and cannot be verified. Never offered — see the note below.</summary>
    CannotBeVerified,

    /// <summary>We could not look. Not the same as "up to date", and must not read like it.</summary>
    CheckFailed,
}

public sealed record SelfUpdateOffer(
    string CurrentVersion,
    string NewVersion,
    string TagName,
    bool IsPrerelease,
    DateTimeOffset? PublishedAt,
    string AssetName,
    string Url,
    string Sha256,
    long? SizeBytes,
    string ReleasePageUrl);

/// <param name="RateLimited">
/// The check failed because GitHub refused a network that asked too often — nothing to fix, a time
/// to wait for (Net/GitHubRateLimit). Shown without the firewall and proxy advice.
/// </param>
/// <param name="Latest">
/// The latest version on the channel when the answer is "up to date" — up to date is said of the
/// copy an update replaces (<see cref="SelfUpdater.Target"/>), and a downloaded copy running beside
/// an installed one can be out of date while that one is not. Null when nothing was published.
/// </param>
public sealed record SelfUpdateCheck(SelfUpdateState State, SelfUpdateOffer? Offer, string? Message,
                                     bool RateLimited = false, string? Latest = null);

public sealed record SelfUpdateResult(string ExecutablePath, string PreviousCopy, string Version,
                                      bool IntoInstalledCopy);

/// <summary>
/// The executable an update replaces, and the version it holds.
/// </summary>
/// <param name="IsInstalledCopy">
/// True when it is the installed copy while ANOTHER copy is running — a downloaded file opened
/// on a computer where UGT Manager is installed.
/// </param>
public sealed record UpdateTarget(string Executable, string Version, bool IsInstalledCopy);

/// <summary>
/// The tool updating itself.
///
/// Three rules decided with the user, and each one is here for a reason that has already bitten
/// somebody somewhere:
///
/// 1. **It offers, it never applies on its own.** Until there is a signing certificate, an update
///    that lands silently is indistinguishable — to the person and to their antivirus — from
///    something else writing to their disk. The moment where the tool replaces its own binary is
///    the single most abusable second in its life; a human says go, every time.
///
/// 2. **Nothing is replaced that could not be verified.** The archive is held to the sha256 we
///    publish beside it, cross-checked against the digest GitHub computes for the same asset.
///    Two independent sources, neither maintained by hand: if they disagree, we stop and say so
///    rather than pick one.
///
/// 3. **The version being replaced survives until the new one has run.** The old binary is not
///    deleted, it is renamed; the next successful launch clears it. So a build that cannot start
///    leaves the working one sitting right there, rather than leaving a person with nothing.
///
/// There is no helper program. A separate updater would be a second executable to ship and a
/// second thing to sign, and it exists only to work around a limitation Windows does not actually
/// have: a running executable cannot be deleted, but it CAN be renamed out of the way.
/// </summary>
public sealed class SelfUpdater
{
    /// <summary>
    /// The mark on a set-aside binary. Searched for at startup, so it has to be recognisable
    /// without knowing which version wrote it.
    /// </summary>
    public const string PreviousMarker = ".previous-";

    private readonly IPlatform _platform;
    private readonly GitHubReleaseClient _releases;
    private readonly GitHubAssets _assets;

    public SelfUpdater(IPlatform platform, GitHubReleaseClient? releases = null,
                       GitHubAssets? assets = null)
    {
        _platform = platform;
        _releases = releases ?? GitHubReleaseClient.ForTool();

        // The digests come from wherever the release list comes from, rather than from GitHub by
        // assumption: a build pointed at another host for testing must not quietly ask the real
        // GitHub about a tag that only exists on the other one, and then report "no digest".
        _assets = assets ?? new GitHubAssets(apiBase: ApiBaseOf(BuildInfo.ToolReleasesApi));
    }

    /// <summary>
    /// The API root behind a releases address: everything before "/repos/".
    /// Returns null — meaning "GitHub" — for any address that does not have that shape.
    /// </summary>
    private static string? ApiBaseOf(string releasesApi)
    {
        var marker = releasesApi.IndexOf("/repos/", StringComparison.OrdinalIgnoreCase);
        return marker > 0 ? releasesApi[..marker] : null;
    }

    /// <summary>Bytes fetched so far, and the total when the server states one.</summary>
    public event Action<long, long?>? Progress;

    /// <summary>The version this process is running.</summary>
    public static string CurrentVersion => BuildInfo.Version;

    /// <summary>
    /// Where this build looks for its own releases, when that is NOT GitHub. Null for a normal
    /// build, so the ordinary case says nothing.
    ///
    /// ⚠ Worth its three lines: a build compiled against another address is indistinguishable on
    /// screen from a broken network — "could not reach the release list" reads as a firewall
    /// whatever the address was. It cost a real half hour of looking for a firewall problem that
    /// did not exist, on a test build that had overwritten the normal one. Someone self-hosting
    /// deserves the same answer for the same reason.
    /// </summary>
    public static string? UnusualReleaseHost
    {
        get
        {
            try
            {
                var host = new Uri(BuildInfo.ToolReleasesApi).Host;
                return host.Equals("api.github.com", StringComparison.OrdinalIgnoreCase)
                    ? null
                    : host;
            }
            catch (UriFormatException)
            {
                return BuildInfo.ToolReleasesApi;
            }
        }
    }

    /// <summary>
    /// The file this process is running from, or null when it cannot be established.
    ///
    /// ProcessPath rather than the assembly location: in a single-file build the assembly has no
    /// path of its own on disk, and Assembly.Location returns an empty string. Reading the wrong
    /// one would have us replacing a file inside a temporary extraction folder.
    /// </summary>
    public static string? RunningExecutable => Environment.ProcessPath;

    /// <summary>
    /// The .AppImage file this process was opened from, or null.
    ///
    /// ⚠ The executable then lives in a read-only image mounted for the session
    /// (<c>$APPDIR/usr/bin</c>), so it cannot replace itself — and the file that could be replaced,
    /// <c>$APPIMAGE</c>, carries its version in its name. What this build does from an AppImage is
    /// what it does from a download: install a copy of itself (the binary inside the image, the
    /// same one the tar.gz ships), and that copy updates itself.
    ///
    /// ⚠ Both variables are inherited by every process the AppImage starts, the installed copy
    /// included ("Open installed copy"). Only a process whose executable is inside APPDIR is the
    /// AppImage.
    /// </summary>
    public static string? RunningAppImage
    {
        get
        {
            var image = Environment.GetEnvironmentVariable("APPIMAGE");
            var mount = Environment.GetEnvironmentVariable("APPDIR");
            if (string.IsNullOrEmpty(image) || string.IsNullOrEmpty(mount) || RunningExecutable is not { } running)
                return null;

            var root = RealPath.Of(mount).TrimEnd('/') + "/";
            return RealPath.Of(running).StartsWith(root, StringComparison.Ordinal) ? image : null;
        }
    }

    /// <summary>
    /// What an update replaces.
    ///
    /// 🔴 **The installed copy, when there is one** — even from a downloaded file opened on that
    /// computer (user, 2026-09-28). The installed copy is what the menu, the shortcut and the
    /// .ugtpack association open; replacing the downloaded file instead left all of them on the old
    /// version, and a note "updates apply to the copy you are running" explained a behaviour nobody
    /// wanted. Without an installation, the running file is the tool (kept on a USB stick, say),
    /// and it replaces itself.
    /// </summary>
    public UpdateTarget? Target()
    {
        var installer = new SelfInstaller(_platform);
        if (installer.Installed() is { } installed && !installer.RunningTheInstalledCopy())
            return new UpdateTarget(installed.Executable, installed.Version, IsInstalledCopy: true);

        return RunningExecutable is { } running ? new UpdateTarget(running, CurrentVersion, IsInstalledCopy: false) : null;
    }

    /// <summary>
    /// Why an update could not be applied here, or null when it could.
    ///
    /// Asked BEFORE downloading fifty megabytes. Someone who put the tool in a read-only place —
    /// Program Files without elevation, /usr on SteamOS — needs to hear that at the moment they
    /// ask, not after a long download that then fails on the last step.
    /// </summary>
    public string? WhyCannotApply()
    {
        var target = Target();
        var executable = target?.Executable;
        if (executable is null)
            return "UGT Manager cannot find where it is running from, so it cannot update itself.";

        if (target is { IsInstalledCopy: false } && RunningAppImage is not null)
            return "An AppImage cannot update itself. Install UGT Manager to get updates, "
                   + "or download the new AppImage.";

        // macOS: the whole bundle is replaced, in the folder holding it — that is where to write.
        var bundle = Detection.MacBundle.BundleOfBinary(executable);
        if (bundle is not null && Detection.MacBundle.IsTranslocated(bundle))
            return "macOS runs UGT Manager from a temporary copy until it is moved. "
                   + "Move it to the Applications folder to get updates.";

        var folder = Path.GetDirectoryName(bundle ?? executable);
        if (folder is null || !Directory.Exists(folder))
            return "UGT Manager cannot find the folder it is running from, so it cannot update itself.";

        try
        {
            var probe = Path.Combine(folder, $".ugt-write-probe-{Guid.NewGuid():N}");
            File.WriteAllText(probe, string.Empty);
            File.Delete(probe);
            return null;
        }
        catch (Exception ex) when (Reading.WriteFailed(ex))
        {
            // The answer on screen is "read-only"; what the system actually said is noted.
            Journal.Note("SelfUpdater write probe", $"{Sanitize.Path(folder)}: {ex.GetType().Name}: {ex.Message}");
            return ReadOnlyFolder(folder);
        }
    }

    private static string ReadOnlyFolder(string folder) =>
        $"UGT Manager cannot write to its folder ({folder}). Move it to a folder you can write to, "
        + "or download the new version yourself.";

    /// <summary>
    /// Looks for a newer build on the given channel.
    ///
    /// Never throws for a network reason: not being able to look is an outcome, and one that must
    /// read differently from "you are up to date". A tool that says "up to date" while offline is
    /// telling someone something it does not know.
    /// </summary>
    public async Task<SelfUpdateCheck> CheckAsync(ReleaseChannel channel = ReleaseChannel.Stable,
                                                  CancellationToken ct = default)
    {
        // Measured against what an update would replace: the installed copy may be older than the
        // file running, and it is the one a newer release is for.
        var target = Target();
        var current = target?.Version ?? CurrentVersion;
        var which = target is { IsInstalledCopy: true } ? "The installed copy (" + current + ")" : current;

        PublishedRelease? release;
        try
        {
            release = await _releases.GetLatestAsync(channel, ct).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Net.GitHubRateLimitException ex)
        {
            return new SelfUpdateCheck(SelfUpdateState.CheckFailed, null, ex.Message, RateLimited: true);
        }
        catch (Exception ex)
        {
            return new SelfUpdateCheck(SelfUpdateState.CheckFailed, null,
                $"Could not reach the release list: {ex.Message}");
        }

        if (release is null)
        {
            // Nothing published on this channel — which is an answer, not a failure. Before the
            // first release exists this is what everyone gets, and reporting it as "could not
            // check" would have every one of them looking for a network problem.
            return new SelfUpdateCheck(SelfUpdateState.UpToDate, null,
                $"Nothing published on the {Describe(channel)} channel yet. {which} is "
                + "the latest.");
        }

        if (!Versions.IsNewer(current, release.Version))
        {
            // The installed copy being current says nothing of the file running: said when it is
            // behind, or the reader takes "up to date" for the window in front of them.
            var behind = target is { IsInstalledCopy: true } && Versions.IsNewer(CurrentVersion, release.Version)
                ? $" This copy ({CurrentVersion}) is out of date."
                : "";
            return new SelfUpdateCheck(SelfUpdateState.UpToDate, null,
                $"{which} is the latest on the {Describe(channel)} channel.{behind}",
                Latest: release.Version);
        }

        var assetName = AssetNameFor(release.Version);
        if (assetName is null)
        {
            return new SelfUpdateCheck(SelfUpdateState.NoBuildForThisSystem, null,
                $"Version {release.Version} exists, but nothing is published for "
                + $"{_platform.OsId}/{_platform.HostArchitecture}.");
        }

        if (!release.Assets.TryGetValue(assetName, out var url))
        {
            return new SelfUpdateCheck(SelfUpdateState.NoBuildForThisSystem, null,
                $"Version {release.Version} does not include {assetName}.");
        }

        string? sha;
        try
        {
            sha = await ResolveChecksumAsync(release, assetName, ct).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            return new SelfUpdateCheck(SelfUpdateState.CannotBeVerified, null, ex.Message);
        }

        if (sha is null)
        {
            return new SelfUpdateCheck(SelfUpdateState.CannotBeVerified, null,
                $"Version {release.Version} has no checksum for {assetName}, so it cannot be "
                + "verified. UGT Manager was not replaced.");
        }

        release.AssetSizes.TryGetValue(assetName, out var size);

        var offer = new SelfUpdateOffer(
            CurrentVersion: current,
            NewVersion: release.Version,
            TagName: release.TagName,
            IsPrerelease: release.IsPrerelease,
            PublishedAt: release.PublishedAt,
            AssetName: assetName,
            Url: url,
            Sha256: sha,
            SizeBytes: size > 0 ? size : null,
            ReleasePageUrl: $"https://github.com/{BuildInfo.ToolRepo}/releases/tag/{release.TagName}");

        return new SelfUpdateCheck(SelfUpdateState.Available, offer, null);
    }

    /// <summary>
    /// Downloads the offered build, checks it, and puts it in place of this one.
    ///
    /// Only ever called after a person said yes. Returns where the previous binary was set aside,
    /// so the caller can say what happened rather than leaving a mystery file behind.
    /// </summary>
    public async Task<SelfUpdateResult> ApplyAsync(SelfUpdateOffer offer,
                                                   CancellationToken ct = default)
    {
        var blocked = WhyCannotApply();
        if (blocked is not null) throw new InvalidOperationException(blocked);

        var target = Target()!;
        var executable = target.Executable;
        var folder = Path.GetDirectoryName(executable)!;

        var staging = Path.Combine(_platform.UserDataDirectory, "update-staging");
        if (Directory.Exists(staging)) Directory.Delete(staging, recursive: true);

        var fetcher = new ArchiveFetcher(staging);
        fetcher.Progress += (done, total) => Progress?.Invoke(done, total);

        // ⚠ No cache key, deliberately. A loader archive is fetched once per game and the same file
        // serves all of them; this one is fetched once and then never again — the tool it updates
        // is the one running. Keeping it would be storing a binary that is already on disk, under
        // its new name.
        var fetched = await fetcher
            .FetchAsync(offer.Url, offer.Sha256, $"installer-{offer.NewVersion}", cacheKey: null,
                        declaredBytes: offer.SizeBytes, ct: ct)
            .ConfigureAwait(false);

        if (Detection.MacBundle.BundleOfBinary(executable) is { } bundle)
        {
            var set = ReplaceBundle(bundle, fetched.ExtractedPath, _platform.ExecutableFileName, offer.CurrentVersion);
            try { Directory.Delete(staging, recursive: true); }
            catch (Exception ex) when (Reading.WriteFailed(ex)) { Faults.Say("SelfUpdater staging", ex, Sanitize.Path(staging)); }
            return new SelfUpdateResult(executable, set, offer.NewVersion, target.IsInstalledCopy);
        }

        var incoming = Path.Combine(fetched.ExtractedPath, _platform.ExecutableFileName);
        if (!File.Exists(incoming))
        {
            throw new InvalidOperationException(
                $"{offer.AssetName} does not contain {_platform.ExecutableFileName}. "
                + "Nothing was replaced.");
        }

        // A name that says what it is and which version it holds, so someone who finds it in their
        // folder can tell whether it matters.
        var previous = $"{executable}{PreviousMarker}{offer.CurrentVersion}";
        var attempt = 1;
        while (File.Exists(previous))
        {
            previous = $"{executable}{PreviousMarker}{offer.CurrentVersion}-{++attempt}";
        }

        // Renaming a running executable is allowed on both systems; deleting it is not. Everything
        // after this point either finishes or puts the old name back.
        File.Move(executable, previous);

        try
        {
            File.Move(incoming, executable);
        }
        catch
        {
            File.Move(previous, executable);
            throw;
        }

        MakeExecutable(executable);
        RefreshCompanionFiles(fetched.ExtractedPath, folder);

        // Staging is disposable — a folder left behind is said, not a failed update.
        try { Directory.Delete(staging, recursive: true); }
        catch (Exception ex) when (Reading.WriteFailed(ex)) { Faults.Say("SelfUpdater staging", ex, Sanitize.Path(staging)); }

        // The installed copy's receipt, the system's list of apps and the .ugtpack association say
        // the new version now — not at its next start, which may be a long way off.
        if (target.IsInstalledCopy) new SelfInstaller(_platform).RecordUpdated(offer.NewVersion);

        return new SelfUpdateResult(executable, previous, offer.NewVersion, target.IsInstalledCopy);
    }

    /// <summary>
    /// 🍎 Puts the downloaded bundle in place of the running one and returns where the old one was
    /// set aside — the same three rules as for a single file, applied to the whole .app.
    ///
    /// ⚠ The whole bundle, never the binary alone: the bundle's ad hoc signature seals its
    /// Info.plist and resources, and a bundle whose binary changed under its seal no longer verifies.
    /// Renaming a running application's bundle is allowed: the open files stay open by identity.
    /// Pure file operations, so the checks can play the sequence.
    /// </summary>
    public static string ReplaceBundle(string bundle, string extractedPath, string executableFileName, string currentVersion)
    {
        var incoming = Path.Combine(extractedPath, Platform.MacPlatform.AppBundleName);
        if (!File.Exists(Path.Combine(incoming, "Contents", "MacOS", executableFileName)))
        {
            throw new InvalidOperationException(
                $"The download does not contain {Platform.MacPlatform.AppBundleName} with its program. Nothing was replaced.");
        }

        var previous = $"{bundle}{PreviousMarker}{currentVersion}";
        var attempt = 1;
        while (Directory.Exists(previous) || File.Exists(previous))
            previous = $"{bundle}{PreviousMarker}{currentVersion}-{++attempt}";

        Directory.Move(bundle, previous);
        try
        {
            Directory.Move(incoming, bundle);
        }
        catch
        {
            Directory.Move(previous, bundle);
            throw;
        }

        MakeExecutable(Path.Combine(bundle, "Contents", "MacOS", executableFileName));
        return previous;
    }

    /// <summary>
    /// Clears binaries set aside by a previous update, and reports how many went.
    ///
    /// Called at startup, and that timing IS the safety net: reaching this line means the new
    /// build launched. Until it does, the previous one is still sitting there under its own name,
    /// ready to be run by anyone who needs it. Nothing here is allowed to throw — a leftover file
    /// is untidy, a tool that will not start is not.
    /// </summary>
    public static int ClearPreviousVersions()
    {
        var executable = RunningExecutable;
        if (executable is null) return 0;

        // macOS: the bundle was set aside whole, beside the one now running.
        if (Detection.MacBundle.BundleOfBinary(executable) is { } bundle) return ClearPreviousBundles(bundle);

        var folder = Path.GetDirectoryName(executable);
        if (folder is null) return 0;

        var cleared = 0;
        try
        {
            var stem = Path.GetFileName(executable) + PreviousMarker;
            foreach (var file in Directory.EnumerateFiles(folder, "*" + PreviousMarker + "*"))
            {
                if (!Path.GetFileName(file).StartsWith(stem, StringComparison.OrdinalIgnoreCase))
                    continue;

                try
                {
                    File.Delete(file);
                    cleared++;
                }
                catch (Exception ex) when (Reading.WriteFailed(ex))
                {
                    // Still locked, or not ours to delete. It will be tried again at the next start.
                    Journal.Note("SelfUpdater.ClearPreviousVersions", $"{Path.GetFileName(file)} left for now ({ex.GetType().Name})");
                }
            }
        }
        catch (Exception ex) when (Reading.Failed(ex))
        {
            // An unreadable folder is not a reason to refuse to start — said.
            Faults.Say("SelfUpdater.ClearPreviousVersions", ex, Sanitize.Path(folder));
        }

        return cleared;
    }

    /// <summary>The bundles an update set aside beside <paramref name="bundle"/>, removed; how many went. Never throws.</summary>
    public static int ClearPreviousBundles(string bundle)
    {
        var folder = Path.GetDirectoryName(bundle);
        if (folder is null) return 0;

        var cleared = 0;
        var stem = Path.GetFileName(bundle) + PreviousMarker;
        try
        {
            foreach (var old in Directory.EnumerateDirectories(folder, stem + "*"))
            {
                try
                {
                    Directory.Delete(old, recursive: true);
                    cleared++;
                }
                catch (Exception ex) when (Reading.WriteFailed(ex))
                {
                    // Not ours to delete, or in use. Tried again at the next start.
                    Journal.Note("SelfUpdater.ClearPreviousBundles", $"{Path.GetFileName(old)} left for now ({ex.GetType().Name})");
                }
            }
        }
        catch (Exception ex) when (Reading.Failed(ex))
        {
            // An unreadable folder is not a reason to refuse to start — said.
            Faults.Say("SelfUpdater.ClearPreviousBundles", ex, Sanitize.Path(folder));
        }

        return cleared;
    }

    /// <summary>
    /// The archive this system needs, named exactly as prepare-release.ps1 writes it.
    ///
    /// ⚠ That script and this method are one contract in two files. Rename an archive there and
    /// every installed copy stops finding its update — quietly, because "no asset for this system"
    /// is a legitimate answer. Change the two together.
    ///
    /// Returns null when we publish nothing for this system, which is a fact to state rather than
    /// a case to work around: handing someone an x64 binary for an arm64 machine would produce a
    /// tool that no longer starts, and the previous one is already renamed by then.
    /// </summary>
    private string? AssetNameFor(string version) => AssetName(_platform.OsId, _platform.HostArchitecture, version);

    /// <summary>The archive for a system and machine, or null when none is published. Pure: held by the checks.</summary>
    public static string? AssetName(string osId, GameArchitecture host, string version) => (osId, host) switch
    {
        ("windows", GameArchitecture.X64) => $"UnityGameTranslatorManager-v{version}-win-x64.zip",
        ("linux", GameArchitecture.X64) => $"UnityGameTranslatorManager-v{version}-linux-x64.tar.gz",
        // Both Mac architectures are built: an Intel build on Apple Silicon would run through Rosetta.
        ("macos", GameArchitecture.X64) => $"UnityGameTranslatorManager-v{version}-osx-x64.tar.gz",
        ("macos", GameArchitecture.Arm64) => $"UnityGameTranslatorManager-v{version}-osx-arm64.tar.gz",
        _ => null,
    };

    /// <summary>
    /// The checksum to hold the download to, from the two places it can be stated.
    ///
    /// The sidecar we publish is the primary: it is written by prepare-release.ps1 at the same
    /// moment as the archive. GitHub's own digest is the second, computed by them from what they
    /// actually store. Either alone is enough to catch a corrupted download. Together they catch
    /// something else: if they disagree, one of the two files has been changed after the fact, and
    /// that is precisely the case where continuing would be the worst possible choice.
    /// </summary>
    private async Task<string?> ResolveChecksumAsync(PublishedRelease release, string assetName,
                                                     CancellationToken ct)
    {
        var sidecar = await _releases.ReadChecksumAsync(release, assetName, ct).ConfigureAwait(false);

        var digests = await _assets
            .GetDigestsAsync(BuildInfo.ToolRepo, release.TagName, ct)
            .ConfigureAwait(false);
        // GitHub not answering leaves the sidecar alone to decide (and the journal says why).
        string? published = null;
        digests?.TryGetValue(assetName, out published);

        if (sidecar is not null && published is not null
            && !string.Equals(sidecar, published, StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException(
                $"The checksum published beside {assetName} does not match the digest GitHub "
                + $"reports for it ({sidecar} against {published}). One of the two was changed "
                + "after the release. Nothing was replaced.");
        }

        return sidecar ?? published;
    }

    /// <summary>
    /// Gives the new binary the execute bit on systems that have one.
    ///
    /// The tar already carries it and extraction preserves it, so this is insurance rather than
    /// the mechanism — but the cost of being wrong is a tool that will not start and a person with
    /// no way to see why, so it is set explicitly.
    /// </summary>
    private static void MakeExecutable(string path)
    {
        if (OperatingSystem.IsWindows()) return;

        try
        {
            File.SetUnixFileMode(path,
                UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute
                | UnixFileMode.GroupRead | UnixFileMode.GroupExecute
                | UnixFileMode.OtherRead | UnixFileMode.OtherExecute);
        }
        catch (Exception ex) when (Reading.WriteFailed(ex) || ex is PlatformNotSupportedException)
        {
            // A filesystem without Unix modes: the bit came from the archive in that case. Said,
            // since "a tool that will not start" (above) is what it would explain.
            Faults.Say("SelfUpdater.MakeExecutable", ex, Sanitize.Path(path));
        }
    }

    /// <summary>
    /// Brings the licence and notice files up to date, and only those already present.
    ///
    /// Refreshed because they are part of what was distributed and can change between versions.
    /// Only the ones already sitting there, because someone who deleted them has said something,
    /// and an updater that puts files back is an updater nobody can tidy up after.
    /// </summary>
    private void RefreshCompanionFiles(string extractedPath, string destination)
    {
        foreach (var source in Directory.EnumerateFiles(extractedPath))
        {
            var name = Path.GetFileName(source);
            if (string.Equals(name, _platform.ExecutableFileName, StringComparison.OrdinalIgnoreCase))
                continue;

            var target = Path.Combine(destination, name);
            if (!File.Exists(target)) continue;

            // A notice file that could not be refreshed is not worth failing an update — said.
            try { File.Copy(source, target, overwrite: true); }
            catch (Exception ex) when (Reading.WriteFailed(ex)) { Faults.Say("SelfUpdater.RefreshCompanionFiles", ex, name); }
        }
    }

    private static string Describe(ReleaseChannel channel) =>
        channel == ReleaseChannel.Beta ? "beta" : "stable";
}
