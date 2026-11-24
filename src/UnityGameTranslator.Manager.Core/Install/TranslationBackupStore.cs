using System.Text.Json;
using System.Text.Json.Nodes;
using UnityGameTranslator.Common;
using UnityGameTranslator.Manager.Core.Detection;
using UnityGameTranslator.Manager.Core.Model;
using UnityGameTranslator.Manager.Core.Platform;

namespace UnityGameTranslator.Manager.Core.Install;

/// <summary>
/// The same history the mod keeps, read and written from here.
///
/// 🔴 **The mod owns this mechanism, and this class is a second window onto it.** Somebody may
/// never install the Manager — that is everybody today — so a safety net living only here would
/// not be one. Every rule (the folder, the two families, their limits, which assets a copy
/// carries, the words a row reads) comes from <see cref="Backups"/>; what differs between the two
/// products is the file access and the drawing, nothing else.
///
/// ⚠ **It also reads what earlier versions left behind.** Three shapes predate this — the
/// `removed/` folder this tool used, and the mod's `translations.json.backup` and `.prepurge` —
/// and each of them is somebody's translation. Listing them as ordinary rows is what stops them
/// being stranded; they age out on their own as the new mechanism takes over.
/// </summary>
public static class TranslationBackupStore
{
    private const string TranslationFile = "translations.json";
    // Inside a copy the ancestor keeps the name it has beside the translation — one spelling, the socle's.
    private const string AncestorFile = LocalTranslationProbe.AncestorFileName;

    /// <summary>Marks an id that names a file left by an earlier version rather than a folder.</summary>
    private const string LegacyPrefix = "legacy:";

    // ── Where ─────────────────────────────────────────────────────────────

    private static string? Root(string gamePath, LoaderDescriptor descriptor)
    {
        var folder = UserDataInventory.FolderFor(gamePath, descriptor);
        return folder is null ? null : Path.Combine(folder, Backups.FolderName);
    }

    private static string Target(string gamePath, LoaderDescriptor descriptor) =>
        Path.Combine(UserDataInventory.FolderFor(gamePath, descriptor)!,
                     LocalTranslationProbe.TranslationFileName);

    // ── Reading ───────────────────────────────────────────────────────────

    /// <summary>Every copy this game holds, newest first, whatever version wrote it.</summary>
    public static IReadOnlyList<BackupEntry> List(string gamePath, LoaderDescriptor descriptor)
    {
        var entries = new List<BackupEntry>();

        var data = UserDataInventory.FolderFor(gamePath, descriptor);
        if (data is null) return entries;

        var root = Path.Combine(data, Backups.FolderName);

        if (Directory.Exists(root))
        {
            foreach (var directory in Directory.EnumerateDirectories(root))
            {
                var name = Path.GetFileName(directory);
                if (!Backups.IsBackupFolder(name, out var saved)) continue;

                // A folder with no translation is not a copy of anything: a write that was
                // interrupted. Offering it would promise a restore that puts nothing back.
                if (!File.Exists(Path.Combine(directory, TranslationFile))) continue;

                entries.Add(ReadAbout(directory, name, saved));
            }
        }

        entries.AddRange(Legacy(data));

        return entries.OrderByDescending(e => e.At).ToList();
    }

    private static BackupEntry ReadAbout(string directory, string id, bool saved)
    {
        var entry = new BackupEntry
        {
            Id = id,
            Reason = saved ? BackupReason.Saved : BackupReason.Unknown,
            WithAssets = saved,

            // ⚠ The folder name is the first answer and a reliable one: only Keep and the Backup
            // button ever produce a `saved-` folder. The description below can only confirm it.
            Kept = saved,
            At = StampOf(id),
        };

        try
        {
            var about = Path.Combine(directory, Backups.AboutFileName);
            if (!File.Exists(about)) return entry;

            if (JsonNode.Parse(File.ReadAllText(about)) is not JsonObject json) return entry;

            if (json["at"]?.GetValue<string>() is { } at && DateTime.TryParse(at, out var parsed))
                entry.At = parsed;

            if (json["reason"]?.GetValue<string>() is { } reason
                && Enum.TryParse<BackupReason>(reason, ignoreCase: true, out var known))
            {
                entry.Reason = known;
            }

            // ⚠ Read, and never un-set: the reason above has just overwritten what the folder name
            // said, and rebuilding "is it kept" from it is the defect this line answers.
            if (json["kept"]?.GetValue<bool>() == true) entry.Kept = true;

            entry.By = json["by"]?.GetValue<string>();
            entry.Label = json["label"]?.GetValue<string>();
            entry.Lines = json["lines"]?.GetValue<int>() ?? 0;
            entry.ByHand = json["by_hand"]?.GetValue<int>() ?? 0;
            entry.Uuid = json["uuid"]?.GetValue<string>();
            entry.WithAssets = json["assets"]?.GetValue<bool>() ?? saved;

            entry.LanguagesKnown = json["languages"]?.GetValue<bool>() ?? false;
            entry.SourceLanguage = json["source_language"]?.GetValue<string>();
            entry.TargetLanguage = json["target_language"]?.GetValue<string>();

            // 🔴 Asked once, of a copy taken before descriptions carried this — the same filling-in
            // the mod does, because either product may be the first to open an old backup folder.
            if (!entry.LanguagesKnown) LearnLanguages(directory, about, json, entry);
        }
        catch (Exception ex) when (Reading.Failed(ex))
        {
            // A description we cannot read costs the row its details, never its existence: the
            // translation beside it is still restorable, and that is the part that matters.
            Faults.Say("TranslationBackupStore.Describe", ex, Path.GetFileName(directory));
        }

        return entry;
    }

    /// <summary>
    /// What earlier versions left: this tool's `removed/` folder, and the two loose files the mod
    /// used to write. Read-only rows — nothing new is ever written in those shapes.
    /// </summary>
    private static IEnumerable<BackupEntry> Legacy(string dataFolder)
    {
        var found = new List<BackupEntry>();

        void Add(string path, DateTime at)
        {
            found.Add(new BackupEntry
            {
                Id = LegacyPrefix + Path.GetRelativePath(dataFolder, path).Replace('\\', '/'),
                At = at,
                Reason = BackupReason.Unknown,
                Lines = LocalTranslationProbe.ReadLines(path)?.Count ?? 0,
                Uuid = UuidIn(path),
                WithAssets = false,
            });
        }

        try
        {
            var removed = Path.Combine(dataFolder, TranslationInstaller.BackupFolderName);
            if (Directory.Exists(removed))
            {
                foreach (var file in Directory.EnumerateFiles(removed, "translations-*.json"))
                    Add(file, File.GetLastWriteTime(file));
            }

            foreach (var loose in new[] { ".backup", ".prepurge" })
            {
                var file = Path.Combine(dataFolder, LocalTranslationProbe.TranslationFileName + loose);
                if (File.Exists(file)) Add(file, File.GetLastWriteTime(file));
            }
        }
        catch (Exception ex) when (Reading.Failed(ex))
        {
            // A folder we cannot read lists nothing — and the journal says why it is empty.
            Faults.Say("TranslationBackupStore.Legacy", ex, Sanitize.Path(dataFolder));
        }

        return found;
    }

    private static DateTime StampOf(string id)
    {
        var dash = id.IndexOf('-');

        return dash >= 0
               && DateTime.TryParseExact(id[(dash + 1)..], "yyyyMMdd-HHmmss",
                                         System.Globalization.CultureInfo.InvariantCulture,
                                         System.Globalization.DateTimeStyles.None, out var at)
            ? at
            : DateTime.MinValue;
    }

    private static string? UuidIn(string path)
    {
        try
        {
            return JsonNode.Parse(File.ReadAllText(path)) is JsonObject json
                ? json["_uuid"]?.GetValue<string>()
                : null;
        }
        catch (Exception ex) when (Reading.Failed(ex))
        {
            // The row then names no lineage.
            Faults.Say("TranslationBackupStore.UuidIn", ex, Sanitize.Path(path));
            return null;
        }
    }

    /// <summary>
    /// Reads what a copy translates out of the copy itself, and writes it into its description so
    /// nobody has to look again.
    ///
    /// ⚠ Never stops the row, and the mark is written even when nothing was found: this fills in a
    /// decoration, and what it must not do is come back on the next draw. A copy whose file cannot
    /// be read is still restorable, which is what the row is for. A failure is said, once.
    /// </summary>
    private static void LearnLanguages(string directory, string aboutPath, JsonObject about,
                                       BackupEntry entry)
    {
        try
        {
            var file = Path.Combine(directory, TranslationFile);
            if (File.Exists(file))
            {
                var (from, into) = LanguagesIn(file);
                entry.SourceLanguage = from;
                entry.TargetLanguage = into;
            }

            entry.LanguagesKnown = true;

            about["languages"] = true;
            about["source_language"] = entry.SourceLanguage;
            about["target_language"] = entry.TargetLanguage;

            File.WriteAllText(aboutPath, about.ToJsonString(new JsonSerializerOptions { WriteIndented = true }));
        }
        catch (Exception ex) when (Reading.Failed(ex))
        {
            // The row keeps its other facts, and the copy is still restorable.
            Faults.Say("TranslationBackupStore.LearnLanguages", ex, Path.GetFileName(directory));
        }
    }

    /// <summary>
    /// What a translation FILE says it translates — not what the game is set to.
    ///
    /// ⚠ Deliberately not LocalTranslationProbe.ReadLanguages, which reads the game's config: a
    /// backup is a copy of a file, and the row describes that copy. A game re-targeted since would
    /// otherwise have every one of its older copies claim the new languages.
    /// </summary>
    private static (string? Source, string? Target) LanguagesIn(string path)
    {
        try
        {
            return JsonNode.Parse(File.ReadAllText(path)) is JsonObject json
                ? (json["_source_language"]?.GetValue<string>(),
                   json["_target_language"]?.GetValue<string>())
                : (null, null);
        }
        catch (Exception ex) when (Reading.Failed(ex))
        {
            Faults.Say("TranslationBackupStore.LanguagesIn", ex, Sanitize.Path(path));
            return (null, null);
        }
    }

    // ── Taking a copy ─────────────────────────────────────────────────────

    /// <summary>What became of a backup asked for — the three answers <c>null</c> used to merge.</summary>
    public enum TakeResult
    {
        /// <summary>The copy is on disk.</summary>
        Taken,
        /// <summary>Nothing worth a copy: no translation file, or one holding no line.</summary>
        NothingToBackUp,
        /// <summary>It should have been taken and was not; the cause is in the journal.</summary>
        Failed,
    }

    /// <summary>
    /// The copy an ACTION takes, before something replaces the translation wholesale.
    ///
    /// 🔴 Called from inside the write, never beside it. Nine call sites across two products each
    /// had to remember, and one forgot — see the note in <see cref="Backups"/>.
    ///
    /// 🔴 **And it says what happened** (2026-10-07). It answered nothing, and its failure was
    /// swallowed: the uninstall then told the person "the translation was backed up one last time"
    /// whatever had happened, and deleted it. A replacing act may still go on without its copy —
    /// that was decided, and stands — but now in the journal's knowledge; the removal reads the
    /// answer and refuses (UninstallEngine.RemoveUserData).
    /// </summary>
    /// <param name="withAssets">
    /// ⚠ False everywhere but one caller. An ordinary replacement leaves the fonts and images in
    /// place, so copying them would duplicate megabytes that never left. The uninstall is the
    /// exception: it deletes them in the same breath, and a backup of a translation whose fonts
    /// are gone restores a translation that cannot be read.
    /// </param>
    public static TakeResult TakeAutomatic(string gamePath, LoaderDescriptor descriptor,
                                           BackupReason reason, string? by = null,
                                           bool withAssets = false)
    {
        if (reason == BackupReason.Saved) return TakeResult.NothingToBackUp;

        var taken = Take(gamePath, descriptor, reason, by, label: null, withAssets: withAssets, out _);
        Prune(gamePath, descriptor);
        return taken;
    }

    /// <summary>
    /// The copy somebody asks for, with the assets the translation names.
    ///
    /// ⚠ **Both refusals, from the socle, on the figure the window shows.** Only the slot ceiling
    /// was checked here, and the window's own `hasTranslation` flag only knew whether the FILE was
    /// there — so a file holding zero lines produced a backup that restores to nothing, takes one of
    /// ten slots nothing evicts, and reads on the row exactly like one holding work.
    ///
    /// ⚠ A translation too damaged to count reads as <see cref="Backups.UnknownLineCount"/> and is
    /// allowed through, deliberately: it is the one here most worth keeping.
    /// </summary>
    /// <param name="platform">What refuses the write while the game runs — see <see cref="GameWrites"/>.
    /// Every write here asks: the mod's own Backups screen works on this same folder while it runs.</param>
    public static string? SaveCopy(IPlatform? platform, string gamePath, LoaderDescriptor descriptor)
    {
        if (GameWrites.WhyNotNow(platform, gamePath) is not null) return null;

        var lines = LocalTranslationProbe.Read(gamePath, descriptor)?.EntryCount ?? 0;

        if (Backups.WhyCannotSave(List(gamePath, descriptor), lines) is not null) return null;

        return Take(gamePath, descriptor, BackupReason.Saved, by: null, label: null,
                    withAssets: true, out var id) == TakeResult.Taken ? id : null;
    }

    private static TakeResult Take(string gamePath, LoaderDescriptor descriptor, BackupReason reason,
                                   string? by, string? label, bool withAssets, out string? id)
    {
        id = null;

        // No folder for this loader: no translation can be there either.
        var root = Root(gamePath, descriptor);
        if (root is null) return TakeResult.NothingToBackUp;

        var source = Target(gamePath, descriptor);
        if (!File.Exists(source)) return TakeResult.NothingToBackUp;   // nothing written yet is not a failure

        // 🔴 **And neither is an empty one, which is worse than nothing.** Here as well as in
        // SaveCopy because the automatic family is where it does the damage: five empty backups
        // rotate the real ones out, and the act behind each of them was the act somebody wanted
        // protecting. Measured on the file about to be copied, so a translation too damaged to
        // count still gets its backup — that is the one most worth having.
        if (!Backups.HasAnythingToBackUp(LocalTranslationProbe.Read(gamePath, descriptor)?.EntryCount ?? 0))
            return TakeResult.NothingToBackUp;

        string? directory = null;
        try
        {
            Directory.CreateDirectory(root);

            var newId = UniqueId(root, reason);
            directory = Path.Combine(root, newId);
            Directory.CreateDirectory(directory);

            File.Copy(source, Path.Combine(directory, TranslationFile), overwrite: true);

            // 🔴 The ancestor travels with the translation. It describes the version both sides
            // agreed on; a file restored under a newer ancestor leaves the next merge comparing
            // against a state that never existed, and nothing would notice.
            var ancestor = Path.Combine(Path.GetDirectoryName(source)!,
                                        LocalTranslationProbe.AncestorFileName);
            if (File.Exists(ancestor))
                File.Copy(ancestor, Path.Combine(directory, AncestorFile), overwrite: true);

            if (withAssets) CopyAssets(gamePath, descriptor, source, directory);

            WriteAbout(directory, source, reason, by, label, withAssets);

            id = newId;
            return TakeResult.Taken;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // A full disk, a folder the game holds, a permission. Said, and answered as Failed: the
            // caller decides whether its act may go on without the copy.
            Faults.Say("TranslationBackupStore.Take", ex, $"{reason} backup of {Sanitize.Path(source)}");

            // A half-written copy would list as a row that restores a broken translation.
            if (directory is not null && Directory.Exists(directory))
            {
                try { Directory.Delete(directory, recursive: true); }
                catch (Exception cleanup) when (cleanup is IOException or UnauthorizedAccessException)
                {
                    Faults.Say("TranslationBackupStore.Take cleanup", cleanup, Sanitize.Path(directory));
                }
            }
            return TakeResult.Failed;
        }
    }

    private static string UniqueId(string root, BackupReason reason)
    {
        var at = DateTime.Now;
        var id = Backups.NewId(reason, at);

        var attempt = 0;
        while (Directory.Exists(Path.Combine(root, id)) && attempt++ < 60)
        {
            at = at.AddSeconds(1);
            id = Backups.NewId(reason, at);
        }

        return id;
    }

    private static void CopyAssets(string gamePath, LoaderDescriptor descriptor, string source,
                                   string directory)
    {
        var data = UserDataInventory.FolderFor(gamePath, descriptor);
        if (data is null) return;

        foreach (var relative in Backups.AssetsToCopy(ImagesInUse(source), FontsInUse(data)))
        {
            try
            {
                var from = Path.Combine(data, relative.Replace('/', Path.DirectorySeparatorChar));
                if (!File.Exists(from)) continue;

                var to = Path.Combine(directory, relative.Replace('/', Path.DirectorySeparatorChar));
                Directory.CreateDirectory(Path.GetDirectoryName(to)!);
                File.Copy(from, to, overwrite: true);
            }
            catch (Exception ex) when (Reading.Failed(ex))
            {
                // One asset lost costs that asset; the translation is what exists nowhere else —
                // and which asset the backup lacks is said.
                Faults.Say("TranslationBackupStore.CopyAssets", ex, relative);
            }
        }
    }

    private static IEnumerable<string?> ImagesInUse(string translationPath)
    {
        var names = new List<string?>();

        try
        {
            if (JsonNode.Parse(File.ReadAllText(translationPath)) is not JsonObject root) return names;
            // ⚠ The key the file WRITES. This read `_images` — a key nothing writes — for as long as
            // the mod did, and every saved copy carried no image. The spelling lives in the socle.
            if (root[TranslationFiles.ImagesSection] is not JsonArray images) return names;

            foreach (var item in images)
            {
                if (item is not JsonObject obj) continue;

                var file = obj[TranslationFiles.ImageFileField]?.GetValue<string>();
                foreach (var legacy in TranslationFiles.ImageFileLegacyFields)
                {
                    if (!string.IsNullOrEmpty(file)) break;
                    file = obj[legacy]?.GetValue<string>();
                }

                names.Add(file);
            }
        }
        catch (Exception ex) when (Reading.Failed(ex))
        {
            // A translation we cannot parse carries no assets we can name: the copy goes without
            // its images, and that is said.
            Faults.Say("TranslationBackupStore.ImagesInUse", ex, Sanitize.Path(translationPath));
        }

        return names;
    }

    /// <summary>
    /// The font SOURCES this game holds. Generated atlases are left out on purpose: rebuilt on
    /// demand, and the largest thing in that folder.
    /// </summary>
    private static IEnumerable<string?> FontsInUse(string dataFolder)
    {
        var names = new List<string?>();

        try
        {
            var fonts = Path.Combine(dataFolder, AssetPacks.FontsFolder);
            if (!Directory.Exists(fonts)) return names;

            // Which files are font sources is the socle's answer, shared with the mod's loader.
            foreach (var file in Directory.EnumerateFiles(fonts))
            {
                if (AssetPacks.IsFontFile(file)) names.Add(Path.GetFileName(file));
            }
        }
        catch (Exception ex) when (Reading.Failed(ex))
        {
            // Unreadable folder, no fonts named: the copy goes without its fonts — said.
            Faults.Say("TranslationBackupStore.FontsInUse", ex, Sanitize.Path(dataFolder));
        }

        return names;
    }

    private static void WriteAbout(string directory, string source, BackupReason reason,
                                   string? by, string? label, bool withAssets)
    {
        try
        {
            // ⚠ Counted from the FILE being copied, not from what the game reports: the copy is
            // of that file, and a row describing something else is a row that lies quietly.
            var lines = LocalTranslationProbe.ReadLines(source);

            var total = lines?.Count ?? 0;
            var byHand = 0;

            if (lines is not null)
            {
                foreach (var line in lines.Values)
                {
                    // The three tags a human is behind: written, settled, deliberately kept.
                    if (line.Tag is "H" or "V" or "S") byHand++;
                }
            }

            var about = new JsonObject
            {
                ["at"] = DateTime.Now.ToString("o"),
                ["reason"] = reason.ToString(),
                ["lines"] = total,
                ["by_hand"] = byHand,
                ["assets"] = withAssets,
            };

            if (!string.IsNullOrEmpty(by)) about["by"] = by;
            if (!string.IsNullOrEmpty(label)) about["label"] = label;
            if (UuidIn(source) is { Length: > 0 } uuid) about["uuid"] = uuid;

            // 🔴 Written from here on, so nobody has to open a translation to draw a row. ⚠ The
            // mark says they were LOOKED FOR, which is not the same as found — a file naming no
            // language is an answer, and must not send the next draw back to the disk.
            var (from, into) = LanguagesIn(source);
            about["languages"] = true;
            about["source_language"] = from;
            about["target_language"] = into;

            File.WriteAllText(Path.Combine(directory, Backups.AboutFileName),
                              about.ToJsonString(new JsonSerializerOptions { WriteIndented = true }));
        }
        catch (Exception ex) when (Reading.Failed(ex))
        {
            // A row without its details is still a row that restores.
            Faults.Say("TranslationBackupStore.WriteAbout", ex, Path.GetFileName(directory));
        }
    }

    private static void Prune(string gamePath, LoaderDescriptor descriptor)
    {
        try
        {
            // 🔴 **Legacy files rotate too** (2026-09-25). They were skipped here, on the reasoning
            // that this rotation did not put them there — while the socle counted them among the
            // automatic copies and this class's own header promised they "age out on their own".
            // So a file from July sat below five newer copies for ever, listed and never dropped.
            // They are what an automatic copy was before copies had folders; they go the same way,
            // and Keep is still there to take one out of the cycle.
            // No platform: pruning only follows a copy just taken, by a write already allowed.
            foreach (var id in Backups.AutomaticToDrop(List(gamePath, descriptor)))
                Delete(null, gamePath, descriptor, id);
        }
        catch (Exception ex) when (Reading.Failed(ex))
        {
            // Tidying, never a reason to fail the act that triggered it — said, since the oldest
            // copies then pile up.
            Faults.Say("TranslationBackupStore.Prune", ex);
        }
    }

    // ── Acting on one ─────────────────────────────────────────────────────

    /// <summary>
    /// Puts a copy back, after keeping what stands there now.
    ///
    /// 🔴 The current state is kept FIRST. Restoring is the one act here that replaces work, and
    /// somebody who picks the wrong row has to be able to walk back out of it.
    ///
    /// ⚠ Answers WHY, not only whether (2026-10-07): the window had one sentence for every failure
    /// ("the backup folder may have been changed by another program"), which sent somebody whose
    /// current translation could not be backed up to close and reopen a window for nothing.
    /// </summary>
    /// <returns>Null when restored; otherwise why, and whether the game's files were partly written.</returns>
    /// <summary>
    /// A file put back that names no language states the pair its backup's description holds (user, 2026-11-24: « vu qu'on a l'info dans la sauvegarde »): a file downloaded
    /// before it was ever played carries none, so it came back with no flags, and the game's setting — which follows the file (GameConfigWriter.FollowTheTranslation) — stayed
    /// where it was. Only a key the file lacks, only a settled language: what the file says is never overwritten.
    /// </summary>
    private static void StateLanguages(string backupDirectory, string restored)
    {
        try
        {
            var about = Path.Combine(backupDirectory, Backups.AboutFileName);
            if (!File.Exists(about) || JsonNode.Parse(File.ReadAllText(about)) is not JsonObject described) return;
            string? from = described["source_language"]?.GetValue<string>(), into = described["target_language"]?.GetValue<string>();
            if (!Languages.IsSettled(from) && !Languages.IsSettled(into)) return;
            if (JsonNode.Parse(File.ReadAllText(restored), documentOptions: new JsonDocumentOptions { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true }) is not JsonObject file) return;
            bool changed = false;
            if (Languages.IsSettled(from) && file["_source_language"] is null) { file["_source_language"] = from; changed = true; }
            if (Languages.IsSettled(into) && file["_target_language"] is null) { file["_target_language"] = into; changed = true; }
            if (changed)
                File.WriteAllText(restored, file.ToJsonString(new JsonSerializerOptions { WriteIndented = true, Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping }));
        }
        catch (Exception ex) when (Reading.Failed(ex))
        {
            // the file is back either way; it only goes without its languages — said
            Faults.Say("TranslationBackupStore.StateLanguages", ex, Path.GetFileName(backupDirectory));
        }
    }

    public static Refusal? Restore(IPlatform? platform, string gamePath, LoaderDescriptor descriptor, string id)
    {
        if (GameWrites.WhyNotNow(platform, gamePath) is { } running) return new Refusal(running);

        // What the failure sentence may claim: whether a copy into the game had begun, and whether
        // the state before it is in the list to go back to.
        var copying = false;
        var before = TakeResult.NothingToBackUp;

        try
        {
            var data = UserDataInventory.FolderFor(gamePath, descriptor);
            if (data is null) return new Refusal(BackupGone);

            var target = Target(gamePath, descriptor);

            // 🔴 a backup of a format the installed mod does not read is not put back (FormatGuard): checked BEFORE the current file is kept, so nothing is touched
            var restoring = id.StartsWith(LegacyPrefix, StringComparison.Ordinal)
                ? Path.Combine(data, id[LegacyPrefix.Length..].Replace('/', Path.DirectorySeparatorChar))
                : Path.Combine(data, Backups.FolderName, id, TranslationFile);
            if (File.Exists(restoring) && FormatGuard.Refusal(gamePath, descriptor, File.ReadAllText(restoring)) is { } tooNew) return new Refusal(tooNew);

            // The way back out is the point of keeping the current state first: without it, no
            // restore (2026-10-07 — its answer was ignored, and a failed copy restored anyway).
            before = TakeAutomatic(gamePath, descriptor, BackupReason.Restored);
            if (before == TakeResult.Failed) return new Refusal(CurrentNotBackedUp);

            if (id.StartsWith(LegacyPrefix, StringComparison.Ordinal))
            {
                var legacy = Path.Combine(data, id[LegacyPrefix.Length..]
                                                .Replace('/', Path.DirectorySeparatorChar));
                if (!File.Exists(legacy)) return new Refusal(BackupGone);

                copying = true;

                File.Copy(legacy, target, overwrite: true);

                // ⚠ No ancestor came with it, so the stale one goes rather than staying to
                // describe an agreement that never happened.
                DropAncestor(data);
                return null;
            }

            var directory = Path.Combine(data, Backups.FolderName, id);
            var source = Path.Combine(directory, TranslationFile);
            if (!File.Exists(source)) return new Refusal(BackupGone);

            copying = true;
            File.Copy(source, target, overwrite: true);
            StateLanguages(directory, target);

            var ancestorSource = Path.Combine(directory, AncestorFile);
            var ancestorTarget = Path.Combine(data, LocalTranslationProbe.AncestorFileName);

            if (File.Exists(ancestorSource)) File.Copy(ancestorSource, ancestorTarget, overwrite: true);
            else DropAncestor(data);

            RestoreAssets(directory, data);
            return null;
        }
        catch (Exception ex) when (Reading.Failed(ex))
        {
            Faults.Say("TranslationBackupStore.Restore", ex, id);
            if (!copying) return new Refusal(Said("Nothing was changed. The backup could not be read."));

            // ⚠ Not "nothing was changed": the translation may already be in place and the
            // ancestor or a font not.
            return new Refusal(
                Said("The backup could not be fully copied into the game.")
                + (before == TakeResult.Taken ? " The translation as it was before is in this list." : ""),
                PartlyWritten: true);
        }
    }

    private static string Said(string fact) => $"{fact} {Journal.DetailsIn}".TrimEnd();

    /// <summary>Why one of this store's acts did not happen, and whether it wrote part of itself first.</summary>
    public sealed record Refusal(string Why, bool PartlyWritten = false);

    /// <summary>The backup asked for is no longer where the list found it.</summary>
    public const string BackupGone =
        "Nothing was changed. The backup folder may have been changed by another program. "
        + "Close this window and open it again.";

    /// <summary>The copy of the current state, taken first so a restore can be undone, failed.</summary>
    public static string CurrentNotBackedUp =>
        Said("Nothing was changed. The current translation could not be backed up first.");

    private static void DropAncestor(string dataFolder)
    {
        try
        {
            var ancestor = Path.Combine(dataFolder, LocalTranslationProbe.AncestorFileName);
            if (File.Exists(ancestor)) File.Delete(ancestor);
        }
        catch (Exception ex) when (Reading.WriteFailed(ex))
        {
            // Leaving it is worse than losing it, but neither is worth failing the restore over —
            // the next merge compares against it, so it is said.
            Faults.Say("TranslationBackupStore.DropAncestor", ex);
        }
    }

    private static void RestoreAssets(string directory, string dataFolder)
    {
        foreach (var folder in Backups.AssetFolders)
        {
            try
            {
                var source = Path.Combine(directory, folder);
                if (!Directory.Exists(source)) continue;

                var target = Path.Combine(dataFolder, folder);
                Directory.CreateDirectory(target);

                foreach (var file in Directory.EnumerateFiles(source))
                    File.Copy(file, Path.Combine(target, Path.GetFileName(file)), overwrite: true);
            }
            catch (Exception ex) when (Reading.Failed(ex))
            {
                // One folder that cannot be put back does not undo the translation that was — but
                // the fonts or images it lacks are said.
                Faults.Say("TranslationBackupStore.RestoreAssets", ex, folder);
            }
        }
    }

    /// <summary>
    /// Duplicate one backup folder, assets included.
    ///
    /// ⚠ Recursive because a copy can carry `fonts/` and `images/` — see
    /// <see cref="Backups.AssetFolders"/>. A flat copy would produce a saved backup that restores
    /// the lines and silently drops the fonts they were written for.
    /// </summary>
    private static void CopyFolder(string source, string destination)
    {
        Directory.CreateDirectory(destination);

        foreach (var file in Directory.EnumerateFiles(source))
            File.Copy(file, Path.Combine(destination, Path.GetFileName(file)), overwrite: true);

        foreach (var folder in Directory.EnumerateDirectories(source))
            CopyFolder(folder, Path.Combine(destination, Path.GetFileName(folder)));
    }

    public static bool Delete(IPlatform? platform, string gamePath, LoaderDescriptor descriptor, string id)
    {
        if (GameWrites.WhyNotNow(platform, gamePath) is not null) return false;

        try
        {
            var data = UserDataInventory.FolderFor(gamePath, descriptor);
            if (data is null) return false;

            if (id.StartsWith(LegacyPrefix, StringComparison.Ordinal))
            {
                var legacy = Path.Combine(data, id[LegacyPrefix.Length..]
                                                .Replace('/', Path.DirectorySeparatorChar));
                if (!File.Exists(legacy)) return false;

                File.Delete(legacy);
                return true;
            }

            var directory = Path.Combine(data, Backups.FolderName, id);
            if (!Directory.Exists(directory)) return false;

            Directory.Delete(directory, recursive: true);
            return true;
        }
        catch (Exception ex) when (Reading.Failed(ex))
        {
            Faults.Say("TranslationBackupStore.Delete", ex, id);
            return false;
        }
    }

    /// <summary>
    /// Moves an automatic copy in with the deliberate ones, so it stops rotating.
    ///
    /// ⚠ A legacy file is promoted by being copied into a proper folder: it has no `about` of its
    /// own, and leaving it loose would keep it at the mercy of the next tidy-up.
    /// </summary>
    public static bool Keep(IPlatform? platform, string gamePath, LoaderDescriptor descriptor, string id)
    {
        if (GameWrites.WhyNotNow(platform, gamePath) is not null) return false;

        try
        {
            var data = UserDataInventory.FolderFor(gamePath, descriptor);
            if (data is null) return false;
            if (!Backups.CanSaveAnother(List(gamePath, descriptor))) return false;

            var root = Path.Combine(data, Backups.FolderName);
            Directory.CreateDirectory(root);

            if (id.StartsWith(LegacyPrefix, StringComparison.Ordinal))
            {
                var legacy = Path.Combine(data, id[LegacyPrefix.Length..]
                                                .Replace('/', Path.DirectorySeparatorChar));
                if (!File.Exists(legacy)) return false;

                var moved = Path.Combine(root, UniqueId(root, BackupReason.Saved));
                Directory.CreateDirectory(moved);
                File.Move(legacy, Path.Combine(moved, TranslationFile));
                WriteAbout(moved, Path.Combine(moved, TranslationFile), BackupReason.Saved,
                           by: null, label: null, withAssets: false);
                return true;
            }

            var directory = Path.Combine(root, id);
            if (!Directory.Exists(directory)) return false;

            var destination = Path.Combine(root, Backups.NewId(BackupReason.Saved, StampOf(id)));
            if (Directory.Exists(destination)) return false;

            // 🔴 **A COPY, never a move.** Keeping one is a decision about a copy of your own; the
            // automatic rotation is a separate mechanism that has to go on rotating. Moving the
            // folder took the row out of the automatic list — so deciding to keep a copy made the
            // list shorter, which reads as having lost one.
            CopyFolder(directory, destination);

            // ⚠ The reason it was taken is kept, not overwritten with "Saved by you": "before
            // installing @Seniorito's translation" is precisely why it is worth keeping.
            Retouch(destination, about => about["kept"] = true);
            return true;
        }
        catch (Exception ex) when (Reading.Failed(ex))
        {
            Faults.Say("TranslationBackupStore.Keep", ex, id);
            return false;
        }
    }

    public static bool Rename(IPlatform? platform, string gamePath, LoaderDescriptor descriptor, string id, string? label)
    {
        if (GameWrites.WhyNotNow(platform, gamePath) is not null) return false;

        try
        {
            var data = UserDataInventory.FolderFor(gamePath, descriptor);
            if (data is null) return false;

            var directory = Path.Combine(data, Backups.FolderName, id);
            if (!Directory.Exists(directory)) return false;

            Retouch(directory, about =>
            {
                if (string.IsNullOrWhiteSpace(label)) about.Remove("label");
                else about["label"] = label!.Trim();
            });

            return true;
        }
        catch (Exception ex) when (Reading.Failed(ex))
        {
            Faults.Say("TranslationBackupStore.Rename", ex, id);
            return false;
        }
    }

    private static void Retouch(string directory, Action<JsonObject> change)
    {
        var path = Path.Combine(directory, Backups.AboutFileName);

        var about = File.Exists(path) && JsonNode.Parse(File.ReadAllText(path)) is JsonObject held
            ? held
            : new JsonObject();

        change(about);

        File.WriteAllText(path, about.ToJsonString(new JsonSerializerOptions { WriteIndented = true }));
    }
}
