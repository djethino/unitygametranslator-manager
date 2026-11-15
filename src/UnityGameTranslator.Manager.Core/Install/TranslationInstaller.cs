using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using UnityGameTranslator.Common;
using UnityGameTranslator.Manager.Core.Detection;
using UnityGameTranslator.Manager.Core.Model;
using UnityGameTranslator.Manager.Core.Platform;

namespace UnityGameTranslator.Manager.Core.Install;

/// <summary>What happened, and whether something was set aside on the way.</summary>
/// <param name="KeptPrevious">
/// There was a translation here and a copy of it was taken before this write.
///
/// 🔴 **A fact, not a path — and that is the whole point of the change.** This used to be the file
/// name inside `removed/`, a second backup mechanism running beside the one with a screen. Every
/// write produced TWO copies of the same file, the Backups list showed both, and the one from
/// `removed/` carried no description: it was dated by its own timestamp and labelled "before
/// something replaced the translation", so two acts read as three rows and one of them behaved
/// differently when kept. What somebody needs here is not where a loose file landed — it is that
/// their previous translation is under Backups.
/// </param>
public sealed record TranslationWriteResult(
    bool Written,
    bool KeptPrevious,
    string? Failure);

/// <summary>A translation that was set aside when something replaced it.</summary>
/// <param name="Lines">How many translated entries it holds — the only size that means anything.</param>
/// <param name="Uuid">Its lineage, so a screen can say whether this account leads or contributed to it.</param>
public sealed record TranslationBackup(string Path, DateTime Replaced, int Lines, string? Uuid);

/// <summary>
/// Puts a downloaded translation into a game, and never loses what was there.
///
/// Two rules, both settled beforehand and neither open for convenience:
///
/// ⚠ **We never merge.** Three-way merge belongs to the mod: it holds the ancestor file, it knows
/// what the player edited since, and it has screens to arbitrate line by line. A second
/// implementation here would be a second truth about the same file, and the one that ran last
/// would win. When someone wants to keep their work AND take this one, the answer is to point
/// them at the mod, not to attempt it.
///
/// ⚠ **We always back up**, even when the file looks recoverable online. The proof that it is
/// recoverable rests on metadata that is sometimes absent, and a rule that skips the backup would
/// one day skip the one that mattered. What changes with that proof is what we SAY, not what we do.
/// </summary>
public sealed class TranslationInstaller
{
    /// <summary>Where replaced files go. Same folder the uninstaller already uses.</summary>
    public const string BackupFolderName = "removed";

    private readonly IPlatform? _platform;

    /// <summary>
    /// ⚠ The platform is what makes a write refuse while the game is open, and it is asked for
    /// rather than optional-by-default on purpose: a caller that forgets it does not get a
    /// silently unguarded writer, it gets a compile error. The null case exists only for callers
    /// holding a game that provably cannot be running — none today.
    /// </summary>
    public TranslationInstaller(IPlatform? platform)
    {
        _platform = platform;
    }

    /// <summary>Whether writing to this game is allowed right now. Null when it is — see <see cref="GameWrites"/>.</summary>
    public string? WhyNotNow(GameInstall game) => GameWrites.WhyNotNow(_platform, game);

    /// <summary>
    /// Writes the file, after moving any existing one aside.
    ///
    /// <paramref name="serverHash"/> is written as _source.hash, which is how the mod later tells
    /// "the server moved on" from "I edited this". Without it every downloaded file would look
    /// locally modified from the first launch, and the mod would offer to merge against nothing.
    /// </summary>
    /// <param name="installedFrom">
    /// Whose translation is being installed, as a mention. It is what the backup row will read,
    /// and the only thing that makes one row tell itself apart from another.
    /// </param>
    /// <param name="siteId">
    /// Which translation on the site this file IS.
    ///
    /// 🔴 **The only thing an anonymous session has.** check-uuid sits behind auth.api, so a mod
    /// with nobody signed in cannot ask what its file is — unless the file says. It records the
    /// hash and, until now, not this: every translation installed from here landed without an id,
    /// and the mod then reported a published translation as never published. The person it failed
    /// for is whoever had no account, which is most people.
    /// </param>
    /// <param name="languages">
    /// The pair the site publishes this translation under — fixed there, and what the file IS.
    ///
    /// 🔴 **Written into the file, as the mod writes it once the site has spoken**
    /// (LanguageState.AlignFromServer). A downloaded file does not carry `_source_language` /
    /// `_target_language` itself, so one installed from here stated no language until the game was
    /// launched — and every screen that describes a file by what it says, the Backups rows first,
    /// showed it without its flags.
    /// </param>
    public TranslationWriteResult Install(GameInstall game, LoaderDescriptor descriptor,
                                          string json, string? serverHash,
                                          string? installedFrom = null, int? siteId = null,
                                          (string? Source, string? Target) languages = default,
                                          BackupReason reason = BackupReason.Installed)
    {
        if (WhyNotNow(game) is { } refusal) return new TranslationWriteResult(false, false, refusal);
        // 🔴 never a format the installed mod does not read (FormatGuard): the one guard of every door that lays a file in a game
        if (FormatGuard.Refusal(game.Path, descriptor, json) is { } tooNew) return new TranslationWriteResult(false, false, tooNew);

        var gamePath = game.Path;
        var folder = UserDataInventory.DataFolder(gamePath, descriptor);
        if (folder is null)
            return new TranslationWriteResult(false, false, UserDataInventory.OutsideGameRefusal);

        var target = Path.Combine(folder, LocalTranslationProbe.TranslationFileName);

        try
        {
            var prepared = StampSource(FormatGuard.Stamped(json), serverHash, siteId, languages);

            Directory.CreateDirectory(folder);

            // 🔴 Kept BEFORE the write, named by the act — see Backups. The old `removed/` file
            // said only "something replaced this, at this time"; a row reading "before installing
            // @Seniorito's translation" is a memory, a date is a lottery.
            TranslationBackupStore.TakeAutomatic(gamePath, descriptor, reason,
                                                 installedFrom);

            // ⚠ The copy was taken just above. The file itself is simply overwritten by the
            // move below — setting it aside as well produced a second, undescribed copy in
            // `removed/`, which is what put two rows in the Backups list for one act.
            var kept = File.Exists(target);

            // Written beside then moved: a file half-written by a crash or a full disk would take
            // the place of a translation that was working a second earlier.
            var temp = target + ".tmp";
            File.WriteAllText(temp, prepared, new UTF8Encoding(false));
            File.Move(temp, target, overwrite: true);

            var ancestor = Path.Combine(folder, LocalTranslationProbe.AncestorFileName);

            // 🔴 An ancestor says "the two sides agreed on this, and it is the PUBLISHED version". That is true of
            // exactly one thing: a file taken from the site, which a server hash names. A file with none (Smart's,
            // an import) never was published: writing it as the ancestor tells the mod every line is common ground,
            // and the first merge then loses a real disagreement or a deletion (found 2026-11-15, measured on the
            // plan of starting from a person's translation). No published version, no ancestor — and the one that
            // stays from another lineage describes an agreement about a file this one is not, so it goes.
            if (string.IsNullOrWhiteSpace(serverHash))
            {
                DropStaleAncestor(ancestor);
                return new TranslationWriteResult(true, kept, null);
            }

            // ⚠ **The one moment when an ancestor is free and exact** (a download): what was just written IS the
            // published version, so the two sides provably agree right now — which is the whole definition of an
            // ancestor. Without it the FIRST merge is blind: once both sides have moved, nothing can tell "I changed
            // this" from "the published version moved", and every disagreement of equal standing has to be put to
            // the user. The mod writes one on its own downloads (SaveAncestorFromRemote).
            //
            // ⚠ Additive, and in the mod's own format; never fatal: an ancestor we failed to write costs precision
            // later, not the translation now.
            try
            {
                var ancestorTemp = ancestor + ".tmp";
                File.WriteAllText(ancestorTemp, json, new UTF8Encoding(false));
                File.Move(ancestorTemp, ancestor, overwrite: true);
            }
            catch (Exception ancestorFailed) when (Reading.WriteFailed(ancestorFailed))
            {
                // 🔴 The ancestor left there describes the PREVIOUS translation's agreement, and the next merge would
                // compare against it without knowing (2026-10-07: this was silent). None is better than a wrong one.
                Faults.Say("TranslationInstaller ancestor", ancestorFailed, Sanitize.Path(ancestor));
                DropStaleAncestor(ancestor);
            }

            return new TranslationWriteResult(true, kept, null);
        }
        catch (Exception ex)
        {
            return new TranslationWriteResult(false, false, $"{ex.GetType().Name}: {ex.Message}");
        }
    }

    /// <summary>
    /// Writes a translation a Smart pass COMPLETED (<see cref="SmartCompletion"/>): the person's own file with the pass's lines brought in.
    ///
    /// 🔴 Same guards as every door that lays a file in a game (a game that runs, an account that is not the game's, a format the installed mod does not read), the file taken
    /// into a backup first (<see cref="BackupReason.SmartCompleted"/>), and written beside then moved. ⚠ The ancestor is NOT touched: completing is a local change like an edit
    /// (<see cref="WriteEditedSession"/>), so what the file last agreed on with a published version is still true.
    /// </summary>
    public TranslationWriteResult WriteCompleted(GameInstall game, LoaderDescriptor descriptor, string completedJson, BackupReason reason = BackupReason.SmartCompleted)
    {
        if (WhyNotNow(game) is { } refusal) return new TranslationWriteResult(false, false, refusal);
        if (FormatGuard.Refusal(game.Path, descriptor, completedJson) is { } tooNew) return new TranslationWriteResult(false, false, tooNew);

        var folder = UserDataInventory.DataFolder(game.Path, descriptor);
        if (folder is null)
            return new TranslationWriteResult(false, false, UserDataInventory.OutsideGameRefusal);

        var target = Path.Combine(folder, LocalTranslationProbe.TranslationFileName);

        try
        {
            Directory.CreateDirectory(folder);
            TranslationBackupStore.TakeAutomatic(game.Path, descriptor, reason, "UGT Manager (Smart)");
            var kept = File.Exists(target);
            var temp = target + ".tmp";
            File.WriteAllText(temp, FormatGuard.Stamped(completedJson), new UTF8Encoding(false));
            File.Move(temp, target, overwrite: true);
            return new TranslationWriteResult(true, kept, null);
        }
        catch (Exception ex)
        {
            return new TranslationWriteResult(false, false, $"{ex.GetType().Name}: {ex.Message}");
        }
    }

    /// <summary>
    /// An ancestor that no longer describes the translation beside it, removed: the next merge
    /// then knows it has none, rather than comparing against an agreement about another file.
    /// </summary>
    private static void DropStaleAncestor(string ancestor)
    {
        try
        {
            if (File.Exists(ancestor)) File.Delete(ancestor);
        }
        catch (Exception ex) when (Reading.WriteFailed(ex))
        {
            Faults.Say("TranslationInstaller stale ancestor", ex,
                       $"{Sanitize.Path(ancestor)} stays and describes the previous translation");
        }
    }

    /// <summary>
    /// Writes a merged translation, and the bookkeeping that has to go with it.
    ///
    /// ⚠ **A merge is not one write, it is three facts**, and getting the other two wrong is worse
    /// than not merging at all — the NEXT comparison would be computed against a baseline that
    /// never existed, inventing conflicts or hiding them:
    ///
    /// · the merged file itself;
    /// · _source.hash ← the published version's hash. It is the version we have now seen, whether
    ///   or not we kept all of it;
    /// · the ancestor ← the PUBLISHED content, NOT the merged one. The ancestor answers "what did
    ///   the two sides last agree on", and what they last agreed on is what was published. Writing
    ///   the merged file there would make every line we just kept look like common ground, so the
    ///   next merge would silently drop them.
    ///
    /// And _local_changes becomes what the merged file has that the published one does not — which
    /// is precisely what still needs publishing.
    /// </summary>
    /// <param name="remoteJson">The published file, written aside as the new ancestor.</param>
    public TranslationWriteResult WriteMerged(GameInstall game, LoaderDescriptor descriptor,
                                              string mergedJson, string remoteJson,
                                              string? serverHash, int aheadOfServer)
    {
        if (WhyNotNow(game) is { } refusal) return new TranslationWriteResult(false, false, refusal);
        if (FormatGuard.Refusal(game.Path, descriptor, mergedJson) is { } tooNew) return new TranslationWriteResult(false, false, tooNew);

        var folder = UserDataInventory.DataFolder(game.Path, descriptor);
        if (folder is null)
            return new TranslationWriteResult(false, false, UserDataInventory.OutsideGameRefusal);

        var target = Path.Combine(folder, LocalTranslationProbe.TranslationFileName);

        try
        {
            var prepared = StampMerged(FormatGuard.Stamped(mergedJson), serverHash, aheadOfServer);

            Directory.CreateDirectory(folder);

            TranslationBackupStore.TakeAutomatic(game.Path, descriptor, BackupReason.Merged);

            // ⚠ The copy was taken just above. The file itself is simply overwritten by the
            // move below — setting it aside as well produced a second, undescribed copy in
            // `removed/`, which is what put two rows in the Backups list for one act.
            var kept = File.Exists(target);

            var temp = target + ".tmp";
            File.WriteAllText(temp, prepared, new UTF8Encoding(false));
            File.Move(temp, target, overwrite: true);

            // ⚠ After the translation, never before: an ancestor updated over a write that then
            // failed would describe an agreement that never happened, and nothing would ever
            // notice. Losing it the other way round only costs the next merge its precision.
            var ancestor = Path.Combine(folder, LocalTranslationProbe.AncestorFileName);
            var ancestorTemp = ancestor + ".tmp";
            File.WriteAllText(ancestorTemp, remoteJson, new UTF8Encoding(false));
            File.Move(ancestorTemp, ancestor, overwrite: true);

            return new TranslationWriteResult(true, kept, null);
        }
        catch (Exception ex)
        {
            return new TranslationWriteResult(false, false, $"{ex.GetType().Name}: {ex.Message}");
        }
    }

    /// <summary>The two facts a merged file has to carry about where it now stands.</summary>
    private static string StampMerged(string json, string? serverHash, int aheadOfServer)
    {
        var node = JsonNode.Parse(json, documentOptions: new JsonDocumentOptions
        {
            CommentHandling = JsonCommentHandling.Skip,
            AllowTrailingCommas = true,
        });

        if (node is not JsonObject root) return json;

        if (!string.IsNullOrWhiteSpace(serverHash))
        {
            if (root["_source"] is not JsonObject source)
            {
                source = new JsonObject();
                root["_source"] = source;
            }

            source["hash"] = serverHash;
        }

        root["_local_changes"] = aheadOfServer;

        return root.ToJsonString(new JsonSerializerOptions
        {
            WriteIndented = true,
            Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        });
    }

    /// <summary>
    /// Writes back a file that came home from a browser edit session.
    ///
    /// ⚠ **Not the same act as installing a downloaded translation, and the difference is not
    /// cosmetic.** A download comes from the server, so it is stamped with the server's hash and
    /// its local-change count is reset — it is, by definition, in step with what was published.
    /// A file that went to an editor and came back is the opposite: the server hash it carries is
    /// still true (nothing was published), and what changed is precisely the local work.
    ///
    /// ⚠ **So the count has to move, and leaving it alone would be dangerous rather than merely
    /// untidy.** <see cref="UnityGameTranslator.Common.Sync.Decide"/> reads "has local changes" to
    /// tell "I edited this" from "the server moved on". A file edited here whose count still said
    /// zero would be read as the second — and the interface would offer to DOWNLOAD over the work
    /// that had just been done.
    ///
    /// The count is raised by the number of entries that actually differ from what was sent. It is
    /// an approximation in one direction only: the mod recomputes it exactly against the ancestor
    /// at the next launch, and until then over-counting merely protects the file, while
    /// under-counting would offer to overwrite it.
    /// </summary>
    /// <param name="sentJson">What was uploaded when the session opened.</param>
    /// <param name="receivedJson">What the session holds now.</param>
    public TranslationWriteResult WriteEditedSession(GameInstall game, LoaderDescriptor descriptor,
                                                     string sentJson, string receivedJson)
    {
        if (WhyNotNow(game) is { } refusal) return new TranslationWriteResult(false, false, refusal);

        // 🔴 what the browser's editor sends back is a file like any other: never a format the installed mod does not read
        if (FormatGuard.Refusal(game.Path, descriptor, receivedJson) is { } tooNew) return new TranslationWriteResult(false, false, tooNew);

        var gamePath = game.Path;
        var folder = UserDataInventory.DataFolder(gamePath, descriptor);
        if (folder is null)
            return new TranslationWriteResult(false, false, UserDataInventory.OutsideGameRefusal);

        var target = Path.Combine(folder, LocalTranslationProbe.TranslationFileName);

        try
        {
            var prepared = StampEdits(sentJson, FormatGuard.Stamped(receivedJson));

            Directory.CreateDirectory(folder);

            TranslationBackupStore.TakeAutomatic(gamePath, descriptor, BackupReason.Edited);

            // ⚠ The copy was taken just above. The file itself is simply overwritten by the
            // move below — setting it aside as well produced a second, undescribed copy in
            // `removed/`, which is what put two rows in the Backups list for one act.
            var kept = File.Exists(target);

            var temp = target + ".tmp";
            File.WriteAllText(temp, prepared, new UTF8Encoding(false));
            File.Move(temp, target, overwrite: true);

            return new TranslationWriteResult(true, kept, null);
        }
        catch (Exception ex)
        {
            return new TranslationWriteResult(false, false, $"{ex.GetType().Name}: {ex.Message}");
        }
    }

    /// <summary>
    /// Records in the game's file that what it holds is now what the site holds — after a publish.
    ///
    /// 🔴 **The third half of publishing, and this tool did not do it.** The mod, after its own
    /// upload, sets `_source.hash` to the hash the site answered, points the ancestor at what was
    /// sent and writes the file with nothing left to publish (UploadPanel, SaveAncestorCache then
    /// SaveCache). Publishing from here sent the file and left it saying it had unpublished lines:
    /// the card went on offering Update, and the game would have met a published version whose
    /// hash it had never seen — a conflict over two identical files.
    ///
    /// ⚠ **Only when the file on disk is still the one that was sent.** Stamping a file that
    /// changed in between would declare published a line the site never received.
    /// </summary>
    /// <param name="sentJson">The content that was uploaded, exactly as read.</param>
    /// <param name="serverHash">The hash the site answered for it.</param>
    /// <param name="siteId">The row the site filed it under.</param>
    /// <param name="languages">The pair it was published under — see <see cref="Install"/>.</param>
    public TranslationWriteResult NotePublished(GameInstall game, LoaderDescriptor descriptor,
                                                string sentJson, string? serverHash, int? siteId,
                                                (string? Source, string? Target) languages = default)
    {
        if (string.IsNullOrWhiteSpace(serverHash))
            return new TranslationWriteResult(false, false, "UGT Website did not say which version it holds.");

        if (WhyNotNow(game) is { } refusal) return new TranslationWriteResult(false, false, refusal);

        var folder = UserDataInventory.DataFolder(game.Path, descriptor);
        if (folder is null)
            return new TranslationWriteResult(false, false, UserDataInventory.OutsideGameRefusal);

        var target = Path.Combine(folder, LocalTranslationProbe.TranslationFileName);

        try
        {
            if (!string.Equals(File.ReadAllText(target), sentJson, StringComparison.Ordinal))
                return new TranslationWriteResult(false, false, "The file changed while it was being sent.");

            var prepared = StampSource(sentJson, serverHash, siteId, languages);

            // ⚠ The ancestor first, as the mod orders it: it is what makes "published" true, and a
            // file saying "nothing to publish" beside an ancestor that disagrees would be counted
            // back up at the mod's next launch.
            var ancestor = Path.Combine(folder, LocalTranslationProbe.AncestorFileName);
            var ancestorTemp = ancestor + ".tmp";
            File.WriteAllText(ancestorTemp, sentJson, new UTF8Encoding(false));
            File.Move(ancestorTemp, ancestor, overwrite: true);

            var temp = target + ".tmp";
            File.WriteAllText(temp, prepared, new UTF8Encoding(false));
            File.Move(temp, target, overwrite: true);

            return new TranslationWriteResult(true, false, null);
        }
        catch (Exception ex)
        {
            return new TranslationWriteResult(false, false, $"{ex.GetType().Name}: {ex.Message}");
        }
    }

    /// <summary>
    /// Raises _local_changes by what the editing session actually changed, leaving every other key
    /// — including _source.hash — exactly as it came back.
    /// </summary>
    private static string StampEdits(string sentJson, string receivedJson)
    {
        var node = JsonNode.Parse(receivedJson, documentOptions: new JsonDocumentOptions
        {
            CommentHandling = JsonCommentHandling.Skip,
            AllowTrailingCommas = true,
        });

        if (node is not JsonObject root) return receivedJson;

        var changed = CountChangedEntries(sentJson, root);
        if (changed <= 0) return receivedJson;

        var previous = root["_local_changes"]?.GetValue<int?>() ?? 0;
        root["_local_changes"] = previous + changed;

        return root.ToJsonString(new JsonSerializerOptions
        {
            WriteIndented = true,
            Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        });
    }

    /// <summary>
    /// How many translated entries differ between what was sent and what came back.
    ///
    /// ⚠ Metadata keys are skipped: they are about the file, not about its content, and the site
    /// rewrites some of them on its own. Counting those would report work nobody did.
    /// </summary>
    private static int CountChangedEntries(string sentJson, JsonObject received)
    {
        JsonNode? sentNode;
        try
        {
            sentNode = JsonNode.Parse(sentJson);
        }
        catch (JsonException ex)
        {
            // Unreadable: every entry is treated as new, which errs towards protecting the file —
            // said, since the count shown is then every line.
            Faults.Say("TranslationInstaller.CountChangedEntries", ex);
            return received.Count;
        }

        if (sentNode is not JsonObject sent) return received.Count;

        var changed = 0;

        foreach (var entry in received)
        {
            if (!TranslationFileLines.IsLine(entry.Key, entry.Value)) continue;

            var before = sent[entry.Key];
            if (before is null)
            {
                changed++;
                continue;
            }

            // Compared as written JSON: an entry is {"v":…,"t":…} or a bare string depending on
            // the file's age, and normalising the two shapes here would be a third opinion about
            // what an entry is.
            if (!string.Equals(before.ToJsonString(), entry.Value?.ToJsonString(), StringComparison.Ordinal))
                changed++;
        }

        return changed;
    }

    /// <summary>
    /// Records the server's hash in the file, leaving everything else exactly as received.
    ///
    /// Edited as a JSON tree for the same reason config.json is: the file carries the mod's own
    /// metadata and possibly keys we have never heard of, and rebuilding it from a model here
    /// would silently drop them.
    /// </summary>
    private static string StampSource(string json, string? serverHash, int? siteId = null,
                                      (string? Source, string? Target) languages = default)
    {
        if (string.IsNullOrWhiteSpace(serverHash) && siteId is null
            && !Languages.IsSettled(languages.Source) && !Languages.IsSettled(languages.Target))
            return json;

        var node = JsonNode.Parse(json, documentOptions: new JsonDocumentOptions
        {
            CommentHandling = JsonCommentHandling.Skip,
            AllowTrailingCommas = true,
        });

        if (node is not JsonObject root) return json;

        // 🔴 `_source` says where the file stands against the server and is « written only once the file has met it » (spec/translation-file): a file with nothing to put in it has none, never an empty one
        // (seen on a file the Smart pass laid, 2026-11-15, which carried `"_source": {}` for the languages alone).
        JsonObject? source = root["_source"] as JsonObject;
        if (source is null && (!string.IsNullOrWhiteSpace(serverHash) || siteId is > 0))
        {
            source = new JsonObject();
            root["_source"] = source;
        }

        if (source is not null && !string.IsNullOrWhiteSpace(serverHash)) source["hash"] = serverHash;

        // ⚠ Written beside the hash, and it is what lets a mod with nobody signed in ask the
        // public endpoint whether this translation has moved. See the parameter.
        if (siteId is > 0 && source is not null) source["site_id"] = siteId.Value;

        // The pair the site holds it under (see Install's parameter). Only a stated language: an
        // unsettled one says nothing, and writing "auto" would claim a pair nobody gave.
        if (Languages.IsSettled(languages.Source)) root["_source_language"] = languages.Source;
        if (Languages.IsSettled(languages.Target)) root["_target_language"] = languages.Target;

        // Freshly taken from the server, so nothing has been changed locally yet. Leaving a count
        // inherited from whoever uploaded it would make the mod believe the player had edits they
        // never made, and offer to merge them.
        root["_local_changes"] = 0;

        // And no setting left to send either: the mod marks one changed since the last sync with
        // this flag, and a file that has just been taken from, or sent to, the site has none.
        root.Remove("_metadata_dirty");

        return root.ToJsonString(new JsonSerializerOptions
        {
            WriteIndented = true,
            Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        });
    }

    /// <summary>
    /// How many replaced translations an OLDER version kept in `removed/` before dropping the
    /// oldest.
    ///
    /// ⚠ Nothing writes that folder any more — see <see cref="TranslationWriteResult"/>. The number
    /// stays because <see cref="TranslationBackupStore"/> still READS what earlier versions left
    /// there, and a bound that changed would silently alter what those installs still show.
    /// </summary>
    public const int BackupsKept = 3;

    /// <summary>
    /// The replaced translations still on disk, newest first, each described by what it CONTAINS.
    ///
    /// ⚠ A dated file name identifies nothing to a reader. What tells one copy from another is how
    /// many lines it holds and which lineage it belongs to — both are in the file, so they are read
    /// from it rather than guessed from when it was written.
    ///
    /// ⚠ The pair of languages is deliberately NOT among them: it lives in config.json, not in the
    /// translation, so a copy set aside carries no record of it. Showing the game's current
    /// languages beside an old file would label it with something that may not be its own.
    /// </summary>
    public static IReadOnlyList<TranslationBackup> Backups(string gamePath, LoaderDescriptor descriptor)
    {
        var folder = BackupFolder(gamePath, descriptor);
        if (folder is null || !Directory.Exists(folder)) return Array.Empty<TranslationBackup>();

        var found = new List<TranslationBackup>();

        foreach (var path in Directory.EnumerateFiles(folder, "translations-*.json"))
        {
            found.Add(new TranslationBackup(
                path,
                File.GetLastWriteTime(path),
                LocalTranslationProbe.ReadLines(path)?.Count ?? 0,
                UuidIn(path)));
        }

        return found.OrderByDescending(b => b.Replaced).ToList();
    }

    private static string? BackupFolder(string gamePath, LoaderDescriptor descriptor) =>
        UserDataInventory.DataFolder(gamePath, descriptor) is { } folder
            ? Path.Combine(folder, BackupFolderName)
            : null;

    /// <summary>The translation file, or null when the catalogue would put it outside the game.</summary>
    private static string? TargetPath(string gamePath, LoaderDescriptor descriptor) =>
        UserDataInventory.DataFolder(gamePath, descriptor) is { } folder
            ? Path.Combine(folder, LocalTranslationProbe.TranslationFileName)
            : null;

    /// <summary>The lineage a set-aside file belongs to, so a screen can say whether it is ours.</summary>
    private static string? UuidIn(string path)
    {
        try
        {
            using var stream = File.OpenRead(path);
            using var document = System.Text.Json.JsonDocument.Parse(stream);

            return document.RootElement.TryGetProperty("_uuid", out var uuid)
                   && uuid.ValueKind == System.Text.Json.JsonValueKind.String
                ? uuid.GetString()
                : null;
        }
        catch (Exception ex) when (Reading.Failed(ex))
        {
            // A copy we cannot parse is still a copy somebody may want back — it simply names no
            // lineage, and the journal says why.
            Faults.Say("TranslationInstaller.UuidIn", ex, Sanitize.Path(path));
            return null;
        }
    }

    /// <summary>
    /// Moves this game's translation out of the way, so another can be started.
    ///
    /// ⚠ Set aside, never deleted — same folder, same bound, same "Put one back" as any other
    /// replacement. Removing is only ever a special case of replacing here.
    ///
    /// ⚠ Refuses while the game is open, for the reason every write on this class refuses: the mod
    /// rewrites the file from memory on its own timer, so a file removed now simply reappears.
    /// </summary>
    public TranslationWriteResult Remove(GameInstall game, LoaderDescriptor descriptor)
    {
        if (WhyNotNow(game) is { } refusal) return new TranslationWriteResult(false, false, refusal);

        var target = TargetPath(game.Path, descriptor);
        if (target is null)
            return new TranslationWriteResult(false, false, UserDataInventory.OutsideGameRefusal);
        if (!File.Exists(target))
            return new TranslationWriteResult(false, false, "This game holds no translation.");

        try
        {
            // ⚠ Kept, and named as such: "when the translation was removed" is the one row
            // somebody will look for after realising they removed the wrong thing.
            TranslationBackupStore.TakeAutomatic(game.Path, descriptor, BackupReason.Removed);

            // ⚠ Deleted, not set aside: the copy was taken on the line above and it is the one
            // with a screen. Moving it as well left a second, undescribed copy in `removed/`.
            File.Delete(target);

            // ⚠ The ancestor goes too. It describes the file that just left, so keeping it would
            // have the mod compare the NEXT translation against a snapshot of a different one —
            // every line reading as "changed since sync" on a file nobody has touched.
            var ancestor = Path.Combine(Path.GetDirectoryName(target)!,
                                        LocalTranslationProbe.AncestorFileName);
            if (File.Exists(ancestor)) File.Delete(ancestor);

            return new TranslationWriteResult(true, true, null);
        }
        catch (Exception ex)
        {
            return new TranslationWriteResult(false, false, ex.Message);
        }
    }

    /// <summary>
    /// Puts back a translation an OLDER version left in `removed/`.
    ///
    /// ⚠ Kept although nothing writes that folder any more: installs made before this still hold
    /// such files, they are still listed, and the one action that reads them must not be the one
    /// that cannot act.
    ///
    /// ⚠ What is in its place is backed up first, so a restore taken by mistake is itself
    /// undoable — through the folder that has a screen, rather than by leaving another loose file
    /// beside the translation.
    /// </summary>
    public static TranslationWriteResult Restore(string gamePath, LoaderDescriptor descriptor,
                                                 string backupPath)
    {
        var target = TargetPath(gamePath, descriptor);
        if (target is null)
            return new TranslationWriteResult(false, false, UserDataInventory.OutsideGameRefusal);

        if (!File.Exists(backupPath))
            return new TranslationWriteResult(false, false, "This backup is no longer on disk.");
        if (FormatGuard.Refusal(gamePath, descriptor, File.ReadAllText(backupPath)) is { } tooNew)
            return new TranslationWriteResult(false, false, tooNew);

        try
        {
            var kept = File.Exists(target);
            if (kept)
            {
                TranslationBackupStore.TakeAutomatic(gamePath, descriptor, BackupReason.Restored);
                File.Delete(target);
            }

            File.Copy(backupPath, target, overwrite: false);
            File.Delete(backupPath);

            return new TranslationWriteResult(true, kept, null);
        }
        catch (Exception ex)
        {
            return new TranslationWriteResult(false, false, ex.Message);
        }
    }

    /// <summary>
    /// Whether the local file could be fetched again from the server as it stands.
    ///
    /// True only when the mod recorded no local changes AND the file it last synced with is the
    /// one the server still holds. Both come from metadata the mod writes, and either can be
    /// missing — an older file, a hand-edited one — in which case the answer is a plain no.
    ///
    /// ⚠ This decides WORDING only. The backup happens either way: a proof that rests on optional
    /// metadata is not a proof to bet somebody's work on.
    /// </summary>
    public static bool LooksRecoverableOnline(LocalTranslation? local, OnlineTranslation? remote)
    {
        if (local is null || remote is null) return false;
        if (local.LocalChanges > 0) return false;
        if (string.IsNullOrWhiteSpace(local.SourceHash) || string.IsNullOrWhiteSpace(remote.FileHash))
            return false;

        return string.Equals(local.SourceHash, remote.FileHash, StringComparison.OrdinalIgnoreCase);
    }
}
