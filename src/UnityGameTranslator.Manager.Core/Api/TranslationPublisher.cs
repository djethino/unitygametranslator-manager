using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using UnityGameTranslator.Common;
using UnityGameTranslator.Manager.Core.Net;

namespace UnityGameTranslator.Manager.Core.Api;

/// <summary>What publishing this file would do, decided by the server and never guessed here.</summary>
public enum PublishOutcome
{
    /// <summary>Nobody has this lineage. It becomes a translation of its own, led by this account.</summary>
    NewTranslation,

    /// <summary>This account already owns this lineage. Its published file is replaced.</summary>
    UpdateMine,

    /// <summary>
    /// Somebody else leads this lineage. The upload becomes a CONTRIBUTION to their translation,
    /// for them to review — it does not replace anything of theirs.
    /// </summary>
    ContributeToTheirs,
}

/// <summary>What the site recorded for a file it just accepted.</summary>
/// <param name="Id">The row, or 0 when the answer was accepted but could not be read.</param>
/// <param name="FileHash">The hash the site now holds for it, when the answer carried one.</param>
public sealed record PublishedTranslation(int Id, string? FileHash);

/// <summary>
/// What this machine READ in the game's own files, sent with a publication as `game_read`
/// (spec/api-v1, UploadBody) and kept by the site on the translation.
///
/// 🔴 **Facts, never the game picked.** The site takes the key other machines resolve the game by
/// from <see cref="ProductName"/> — the title picked is a display name only — and refuses the upload
/// when a Steam id read here contradicts the pick (`game_mismatch`).
/// </summary>
/// <param name="ProductName">`app.info`'s second line — what Unity calls the game.</param>
/// <param name="CompanyName">`app.info`'s first line.</param>
/// <param name="SteamId">A Steam app id found on disk.</param>
/// <param name="SteamIdFrom">Where: "appmanifest" or "steam_appid.txt".</param>
/// <param name="Engine">The engine, as stores name it: "Unity".</param>
public sealed record GameRead(string? ProductName, string? CompanyName, string? SteamId,
                              string? SteamIdFrom, string? Engine = "Unity");

/// <summary>
/// Where a file stands in its lineage, as the server sees it, before anything is sent.
/// </summary>
/// <param name="MainOwner">
/// Who leads the lineage, when it is not this account. The one fact that turns "publish" into
/// "propose to somebody", and the reason this is asked BEFORE uploading rather than discovered
/// after.
/// </param>
/// <param name="BranchesCount">Contributions waiting on this account's own Main, when it has one.</param>
/// <param name="ServerFileHash">The published file's hash, when this account owns it.</param>
/// <param name="OnABranch">
/// This account's own row in the lineage is a CONTRIBUTION, not a translation of its own.
///
/// 🔴 Not the same question as <see cref="PublishOutcome.ContributeToTheirs"/>, and conflating the
/// two is a mistake that shows. That outcome means "you have no row here yet and sending one would
/// make you a contributor"; this flag means "you already are one". An established contributor comes
/// back through <see cref="PublishOutcome.UpdateMine"/> — so reading the outcome alone offered them
/// a "This translation is finished" box that the server discards on arrival, because a branch always
/// inherits its Main's.
/// </param>
/// <param name="Notes">The description carried by this account's row, as the server holds it.</param>
/// <param name="ResourcesUrl">
/// The link carried by this account's row — its OWN, never the Main's it may be borrowing for
/// display. Sending an inherited link back would pin a branch to a copy of it.
/// </param>
/// <param name="Status">"complete" or "in_progress", as published. Never guessed here.</param>
/// <param name="RowId">This account's own row, the one anything written goes to.</param>
/// <param name="AcceptsBranches">
/// Whether this lineage takes contributions — the Main's own decision.
///
/// ⚠ Null on a server that predates the field, and null is NOT "no": announcing that somebody
/// works alone because a server said nothing would put words in their mouth.
/// </param>
/// <param name="BranchFrozen">
/// A branch on a Main that has since closed. Nothing can be done with it as a branch any more —
/// not publishing, not even describing it — and the way on is to publish it as its own translation.
/// </param>
/// <param name="MainMissing">
/// A branch whose Main has been removed by its author. Same wall as <paramref name="BranchFrozen"/>
/// and a different sentence: what they were building on is not published any more, so their copy is
/// the only one left.
/// </param>
/// <param name="MainAbandoned">
/// A branch whose Main is still published and whose owner erased their account. Nobody will ever
/// read a contribution to it — and unlike the two above, nothing about the lineage looks wrong.
/// </param>
/// <param name="SourceLanguage">
/// The language the LINEAGE is published from — this account's own row when it has one, the
/// Main's otherwise. Null on nothing published yet.
///
/// 🔴 **On an update or a contribution this is the pair, full stop.** The server keeps the
/// languages a lineage was published with and ignores whatever an upload sends
/// (TranslationService::resolveLanguages), so what the file or the game's config say is at best
/// the same thing and at worst stale. See <see cref="PublishLanguages"/> for who decides what.
/// </param>
/// <param name="TargetLanguage">The language the lineage is published into, under the same rule.</param>
public sealed record LineageStanding(PublishOutcome Outcome, string? MainOwner,
                                     int? BranchesCount, string? ServerFileHash,
                                     bool OnABranch = false, string? Notes = null,
                                     string? ResourcesUrl = null, string? Status = null,
                                     int? RowId = null, bool? AcceptsBranches = null,
                                     bool BranchFrozen = false,
                                     bool? MainMissing = null, bool? MainAbandoned = null,
                                     string? SourceLanguage = null, string? TargetLanguage = null,
                                     LineageGame? Game = null, bool? GameSwitchPending = null,
                                     int? KeepsFormat = null)
{
    /// <summary>
    /// The wall a SEND meets when this server keeps a lower format of file than the translation is in — the socle's rule
    /// (<see cref="Uploads.FormatWall"/>), or null. 🔴 The server was just asked, so « it said no format » means the format 1, never « unknown ».
    /// <paramref name="fileFormat"/> is the file's own (<see cref="Install.FormatGuard.FormatOf"/>).
    /// </summary>
    public string? FormatWall(int fileFormat) =>
        Uploads.FormatWall(Act, new LocalFacts { FileFormat = fileFormat }, new ServerFacts { Checked = true, KeepsFormat = KeepsFormat })?.Whole;

    /// <summary>
    /// The wall a contribution meets when the lineage is filed under another game than the one
    /// confirmed in this game (its Main moved) — the socle's rule (Uploads.GameWall), or null.
    /// </summary>
    public string? GameWall(GameChoice? confirmed) =>
        Uploads.GameWall(Act, OnABranch, confirmed, Game)?.Whole;

    /// <summary>Whether this account has a row here at all — the thing details can be edited on.</summary>
    public bool HasARowOfItsOwn => Outcome == PublishOutcome.UpdateMine;

    /// <summary>
    /// Where this file stands, in the socle's terms — the same axis the card's badges read.
    /// </summary>
    public Publication Publication => Publications.Of(
        hereOnDisk: true,
        onTheSite: Outcome != PublishOutcome.NewTranslation,
        yours: Outcome == PublishOutcome.UpdateMine);

    /// <summary>
    /// What sending the file would become, weighed by the shared rule from what the server just
    /// said. 🔴 This — not <see cref="Outcome"/> — decides what the tool may do: the outcome says
    /// who leads the lineage, the act says whether a send can land there at all.
    /// </summary>
    public UploadAct Act =>
        Uploads.ActOf(Publication, OnABranch, AcceptsBranches, MainMissing, MainAbandoned, BranchFrozen)
        ?? UploadAct.Upload;

    /// <summary>The wall in front of that act, in the socle's words, or null when there is none.</summary>
    public string? Wall =>
        Uploads.Wall(Publication, OnABranch, MainOwner, AcceptsBranches, MainMissing, MainAbandoned, BranchFrozen);

    /// <summary>Whether the author's "finished" declaration is theirs to make on this row.</summary>
    public bool MayDeclareFinished => HasARowOfItsOwn && !OnABranch;

    /// <summary>
    /// Whether the contributions decision is theirs to make. Same test as the one above, and for
    /// the same reason: both belong to the Main, and a branch shown either would be answering for
    /// somebody else's translation.
    /// </summary>
    public bool MayDecideContributions => MayDeclareFinished;

    /// <summary>
    /// What will happen, said before it happens — in the socle's sentence, the one the mod's card
    /// and the Manager's badges already show for the same state, plus what is waiting on a Main.
    ///
    /// ⚠ It had a wording of its own here for the three cases, which is how one fact ends up read
    /// two ways by a person moving between the products. What is added is the one thing the
    /// socle's tag does not carry: the contributions a Main has not been through.
    /// </summary>
    public string Describe()
    {
        var said = Publications.Effect(Publication, MainOwner);

        var waiting = OnABranch ? "" : Contributions.WhatIsWaiting(BranchesCount ?? 0, null);
        return waiting.Length == 0 ? said : said + " " + waiting;
    }
}

/// <summary>
/// Publishing a translation from this tool, under the account signed in HERE.
///
/// ⚠ **Whether this account may act at all is decided before anything is sent**, by
/// <see cref="ServerIdentity"/>. One machine holds games belonging to different people, and the
/// game folder is shared between operating-system accounts — so "I am signed in" is never the same
/// question as "this game is mine".
///
/// ⚠ **What an upload BECOMES is decided by the server, never here.** The client asks check-uuid
/// and reports the answer; the site's own ownership rules do the rest. A client that decided for
/// itself would eventually decide differently from the site, and the case where it mattered would
/// be somebody's translation being replaced.
/// </summary>
public sealed class TranslationPublisher
{
    private readonly HttpClient _http;

    public TranslationPublisher(HttpClient? http = null)
    {
        // Uploads whole translation files; a slow link on a large game is not an error.
        _http = http ?? Http.Create(TimeSpan.FromSeconds(60));
    }

    /// <summary>Why the last call failed, in words a user can act on. Null after a success.</summary>
    public string? LastError { get; private set; }

    /// <summary>
    /// Ask the server what publishing this lineage would do, without sending the file.
    ///
    /// Returns null when the question could not be asked at all — which is NOT the same as "it
    /// would be new", and must never be treated as such: guessing "new" on a failed lookup is how
    /// a contribution turns into a claim over somebody else's lineage.
    /// </summary>
    public async Task<LineageStanding?> CheckAsync(string uuid, string apiToken,
                                                   CancellationToken ct = default)
    {
        LastError = null;

        if (string.IsNullOrWhiteSpace(uuid))
        {
            LastError = "This translation file has no lineage ID, so UGT Manager cannot publish it. "
                      + "Launch the game once with UGT Mod to give it one.";
            return null;
        }

        try
        {
            var url = $"{BuildInfo.ApiBaseUrl}/translations/check-uuid?uuid={Uri.EscapeDataString(uuid)}";
            using var request = new HttpRequestMessage(HttpMethod.Get, url);
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", apiToken);

            using var response = await _http.SendAsync(request, ct).ConfigureAwait(false);
            var body = await response.Content.ReadAsStringAsync(ct).ConfigureAwait(false);

            if (!response.IsSuccessStatusCode)
            {
                LastError = Describe((int)response.StatusCode, body);
                return null;
            }

            using var document = JsonDocument.Parse(body);
            var root = document.RootElement;

            var exists = root.TryGetProperty("exists", out var e) && e.ValueKind == JsonValueKind.True;
            var role = Text(root, "role");

            // Ours: the answer carries our own row, whatever its role in the lineage.
            if (exists && role is "main" or "fork" or "branch")
            {
                int? branches = root.TryGetProperty("branches_count", out var b)
                                && b.ValueKind == JsonValueKind.Number && b.TryGetInt32(out var count) ? count : null;

                var mine = root.TryGetProperty("translation", out var block)
                           && block.ValueKind == JsonValueKind.Object
                    ? block
                    : default;

                var has = mine.ValueKind == JsonValueKind.Object;

                return new LineageStanding(
                    PublishOutcome.UpdateMine, null, branches,
                    has ? Text(mine, "file_hash") : null,
                    OnABranch: role == "branch",
                    Notes: has ? Text(mine, "notes") : null,
                    // ⚠ The row's OWN link. "resources_url" beside it is the effective one — a
                    // branch's Main's, when the branch has none — and is for showing, not for
                    // sending back. Falls back on servers older than the distinction.
                    ResourcesUrl: has ? Text(mine, "resources_url_own") ?? Text(mine, "resources_url") : null,
                    Status: has ? Text(mine, "status") : null,
                    RowId: has && mine.TryGetProperty("id", out var rowId) && rowId.TryGetInt32(out var row)
                        ? row
                        : null,
                    AcceptsBranches: Flag(root, "accepts_branches"),
                    BranchFrozen: Flag(root, "branch_frozen") == true,

                    // Read here so the publish path can refuse before sending, the way it already
                    // does for a frozen branch. Null on a server that predates them, and null is
                    // "not asked" — never "the Main is fine".
                    MainMissing: Flag(root, "main_missing"),
                    MainAbandoned: Flag(root, "main_abandoned"),

                    // The pair this row was published under. A branch's is its Main's — the
                    // server made it inherit — so reading our own row answers for both.
                    SourceLanguage: has ? Text(mine, "source_language") : null,
                    TargetLanguage: has ? Text(mine, "target_language") : null,

                    // The game the lineage is filed under, and whether this branch is held since
                    // its Main moved. Null on a server that predates them.
                    Game: GameOf(root),
                    GameSwitchPending: Flag(root, "game_switch_pending"),
                    KeepsFormat: KeepsFormatOf(root));
            }

            // Somebody else's lineage: we would be contributing to it — if they take contributions.
            if (exists && root.TryGetProperty("main", out var main) && main.ValueKind == JsonValueKind.Object)
                return new LineageStanding(PublishOutcome.ContributeToTheirs, Text(main, "uploader"),
                                           null, null,
                                           AcceptsBranches: Flag(root, "accepts_branches"),

                                           // ⚠ Here too, and not only on our own row: somebody
                                           // holding this file and about to contribute for the
                                           // first time meets the same wall, and meets it before
                                           // the work rather than after.
                                           MainAbandoned: Flag(root, "main_abandoned"),

                                           // A contribution inherits the Main's pair on arrival,
                                           // so this is what the sender is told, before sending.
                                           SourceLanguage: Text(main, "source_language"),
                                           TargetLanguage: Text(main, "target_language"),
                                           Game: GameOf(root),
                                           KeepsFormat: KeepsFormatOf(root));

            // Exists without either shape: unknown to us, and inventing a reading would be worse
            // than saying so.
            if (exists)
            {
                LastError = "UGT Website answered in a way this version of UGT Manager does not "
                          + "understand. Update UGT Manager, or publish from the game with UGT Mod.";
                return null;
            }

            return new LineageStanding(PublishOutcome.NewTranslation, null, null, null, KeepsFormat: KeepsFormatOf(root));
        }
        catch (Exception ex)
        {
            LastError = Net.Http.Describe(ex, "UGT Website");
            return null;
        }
    }

    /// <summary>
    /// Send the file.
    ///
    /// ⚠ <paramref name="contentJson"/> goes as TEXT, exactly as it sits on disk. The server parses
    /// and validates it itself, and every key it carries — including ones this tool has never heard
    /// of — has to arrive intact.
    /// </summary>
    /// <param name="notes">
    /// The description to store. 🔴 <b>Null does NOT mean "keep".</b> The endpoint writes this
    /// field from the request on every update, so an absent one stores null — which is how this
    /// tool erased, on each publish, the description its author had written on the site or in the
    /// game. A caller with nothing new to say must send back what the server already holds
    /// (<see cref="LineageStanding.Notes"/>), not nothing.
    /// </param>
    /// <param name="resourcesUrl">The link to fonts or images, under the same rule as notes.</param>
    /// <param name="status">
    /// "complete" or "in_progress". This one IS kept when omitted — the endpoint reads it as
    /// `?? existing`. The asymmetry is the server's, and it is why the two are documented apart
    /// rather than together.
    /// </param>
    /// <returns>
    /// The published row and the hash the site now holds for it, or null on failure. The hash is
    /// what the file must record as `_source.hash` — see TranslationInstaller.NotePublished.
    /// </returns>
    /// <param name="company">
    /// The studio Unity records beside the product name, when the game states one.
    ///
    /// 🔴 **It is what turns a weak name into an identity.** A product called "Game" or "Prototype"
    /// identifies nothing; with the studio beside it, two machines looking at the same folder agree
    /// without anybody typing anything. The site keeps the pair as `unity_name`/`unity_company` and
    /// resolves with it — see the migration that added them, and what their absence used to cost.
    /// </param>
    public async Task<PublishedTranslation?> PublishAsync(string contentJson, string apiToken,
                                         string? steamId, string? gameName,
                                         string sourceLanguage, string targetLanguage,
                                         string? notes = null, string? status = null,
                                         string? resourcesUrl = null,
                                         bool? acceptsBranches = null,
                                         string? company = null,
                                         bool adultDeclared = false,
                                         Common.GameCandidates.Pick? pick = null,
                                         GameRead? read = null,
                                         CancellationToken ct = default)
    {
        LastError = null;

        if (string.IsNullOrWhiteSpace(steamId) && string.IsNullOrWhiteSpace(gameName) && pick is null)
        {
            LastError = "This game has neither a Steam id nor a name to publish under.";
            return null;
        }

        // ⚠ Language NAMES, not codes: the endpoint checks them against the catalogue, and a code
        // is refused outright — which is the good outcome compared to publishing under a language
        // nobody searches by. Which two names to send is PublishLanguages' decision, taken before
        // this is called; a blank here is a caller that skipped it.
        if (string.IsNullOrWhiteSpace(sourceLanguage) || string.IsNullOrWhiteSpace(targetLanguage))
        {
            LastError = "Set the source and target languages before publishing.";
            return null;
        }

        try
        {
            var payload = new MemoryStream();
            using (var writer = new Utf8JsonWriter(payload))
            {
                writer.WriteStartObject();
                if (!string.IsNullOrWhiteSpace(steamId)) writer.WriteString("steam_id", steamId);
                if (!string.IsNullOrWhiteSpace(gameName)) writer.WriteString("game_name", gameName);

                // ⚠ Sent whenever the game states one. An older site ignores an unknown field, so
                // this costs nothing where it is not understood.
                if (!string.IsNullOrWhiteSpace(company)) writer.WriteString("game_company", company);

                // 🔴 The hit picked, as it was given — the site files the translation under THAT
                // game and never searches its title again (analyse/identite-des-jeux-parcours.md).
                if (pick is not null)
                {
                    writer.WriteStartObject("game_pick");
                    writer.WriteString("source", pick.Source);
                    writer.WriteString("id", pick.Id);
                    writer.WriteEndObject();
                }

                // What this machine read in the game's files — facts, kept on the translation.
                if (read is not null)
                {
                    writer.WriteStartObject("game_read");
                    WriteIfAny(writer, "product_name", read.ProductName);
                    WriteIfAny(writer, "company_name", read.CompanyName);
                    WriteIfAny(writer, "steam_id", read.SteamId);
                    WriteIfAny(writer, "steam_id_from", read.SteamIdFrom);
                    WriteIfAny(writer, "engine", read.Engine);
                    writer.WriteEndObject();
                }
                writer.WriteString("source_language", sourceLanguage);
                writer.WriteString("target_language", targetLanguage);
                writer.WriteString("content", contentJson);

                // ⚠ Written whenever the caller STATED something, empty string included — that is
                // how a description or a link gets cleared on purpose. Omitted only when the
                // caller passed null, which by the rule above means "I have nothing to say about
                // this field", and costs the stored value. See the parameter docs.
                if (notes is not null)
                {
                    if (notes.Length == 0) writer.WriteNull("notes");
                    else writer.WriteString("notes", notes);
                }

                // ⚠ Empty rather than "" would be refused: the endpoint validates this as a URL
                // when present, so a blank must go as null to mean "no link".
                if (resourcesUrl is not null)
                {
                    if (resourcesUrl.Length == 0) writer.WriteNull("resources_url");
                    else writer.WriteString("resources_url", resourcesUrl);
                }

                // ⚠ OMITTED rather than defaulted when null. The server then keeps whatever the
                // translation already had — which is how this tool has always behaved, and why it
                // never undid a "complete" the way the mod did. A caller that has no opinion must
                // send nothing at all.
                if (!string.IsNullOrWhiteSpace(status)) writer.WriteString("status", status);

                // Same rule as status: omitted when the caller has no opinion, so the server keeps
                // what it holds. Null is what a branch sends — the decision is its Main's.
                if (acceptsBranches is bool takes) writer.WriteBoolean("accepts_branches", takes);

                // Only ever true, from a first publication whose window offered the box and had it
                // ticked; the site applies it only if this upload adds the game (Common.AdultMarks).
                if (adultDeclared) writer.WriteBoolean("adult_declared", true);

                writer.WriteEndObject();
            }

            using var request = new HttpRequestMessage(HttpMethod.Post, $"{BuildInfo.ApiBaseUrl}/translations");
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", apiToken);
            request.Content = new ByteArrayContent(payload.ToArray());
            request.Content.Headers.ContentType = new MediaTypeHeaderValue("application/json");

            using var response = await _http.SendAsync(request, ct).ConfigureAwait(false);
            var body = await response.Content.ReadAsStringAsync(ct).ConfigureAwait(false);

            if (!response.IsSuccessStatusCode)
            {
                LastError = Describe((int)response.StatusCode, body);
                return null;
            }

            using var document = JsonDocument.Parse(body);
            var root = document.RootElement;

            if (root.TryGetProperty("translation", out var translation)
                && translation.ValueKind == JsonValueKind.Object
                && translation.TryGetProperty("id", out var id) && id.TryGetInt32(out var value))
            {
                var hash = translation.TryGetProperty("file_hash", out var fileHash)
                           && fileHash.ValueKind == JsonValueKind.String
                    ? fileHash.GetString()
                    : null;

                return new PublishedTranslation(value, hash);
            }

            // Accepted, and we could not read the id. The work is published either way, so this is
            // reported as a success with nothing to link to rather than as a failure.
            return new PublishedTranslation(0, null);
        }
        catch (Exception ex)
        {
            LastError = Net.Http.Describe(ex, "UGT Website");
            return null;
        }
    }

    /// <summary>
    /// Change what is SAID about a published translation, without sending the file.
    ///
    /// 🔴 A description or a link is not a release. Doing this through an upload would send
    /// whatever else the local file has gained since it was last published — so it goes to its own
    /// endpoint, which touches those three fields and nothing else.
    ///
    /// ⚠ Each argument is sent only when it is non-null: null means "no opinion", empty means
    /// "clear it". The endpoint reads absence the same way, so a caller can fix a link without
    /// restating a description it never read.
    ///
    /// ⚠ <paramref name="status"/> must be null on a branch. The server refuses it rather than
    /// ignoring it — a contribution inherits its Main's — and reporting that refusal as an error
    /// is right: the alternative is a client believing it set something.
    /// </summary>
    /// <returns>True when the change was stored.</returns>
    /// <param name="acceptsBranches">
    /// The Main's decision on contributions, or null when the caller has none to give — a branch,
    /// which may not answer for the lineage it contributes to.
    /// </param>
    public async Task<bool> UpdateDetailsAsync(int translationId, string apiToken,
                                               string? notes = null, string? resourcesUrl = null,
                                               string? status = null,
                                               bool? acceptsBranches = null,
                                               CancellationToken ct = default)
    {
        LastError = null;

        try
        {
            var payload = new MemoryStream();
            using (var writer = new Utf8JsonWriter(payload))
            {
                writer.WriteStartObject();

                if (notes is not null)
                {
                    if (notes.Length == 0) writer.WriteNull("notes");
                    else writer.WriteString("notes", notes);
                }

                if (resourcesUrl is not null)
                {
                    if (resourcesUrl.Length == 0) writer.WriteNull("resources_url");
                    else writer.WriteString("resources_url", resourcesUrl);
                }

                if (!string.IsNullOrWhiteSpace(status)) writer.WriteString("status", status);

                // ⚠ Sent only when there is an answer. Null means "not this caller's to decide" —
                // a branch — and writing false there would close a Main that never asked.
                if (acceptsBranches is bool open) writer.WriteBoolean("accepts_branches", open);

                writer.WriteEndObject();
            }

            var url = $"{BuildInfo.ApiBaseUrl}/translations/{translationId}/details";
            using var request = new HttpRequestMessage(HttpMethod.Patch, url);
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", apiToken);
            request.Content = new ByteArrayContent(payload.ToArray());
            request.Content.Headers.ContentType = new MediaTypeHeaderValue("application/json");

            using var response = await _http.SendAsync(request, ct).ConfigureAwait(false);

            if (response.IsSuccessStatusCode) return true;

            var body = await response.Content.ReadAsStringAsync(ct).ConfigureAwait(false);

            // ⚠ 404 is the one worth its own words: this endpoint arrived after the tool did, so a
            // site that has not been updated answers "no such route" — which is not the user
            // having done anything wrong, and must not read as one.
            LastError = (int)response.StatusCode == 404
                ? "This version of UGT Website cannot edit the details alone yet. Publish from the "
                  + "game with UGT Mod to change them."
                : Describe((int)response.StatusCode, body);

            return false;
        }
        catch (Exception ex)
        {
            LastError = Net.Http.Describe(ex, "UGT Website");
            return false;
        }
    }

    /// <summary>
    /// The server's own words when it sent any, its status code when it did not.
    ///
    /// ⚠ Bounded and taken only from known fields: echoing an arbitrary response body into the
    /// interface would put a remote server in charge of what this window says.
    /// </summary>
    /// <summary>A field written only when there is something in it — absent is "not read".</summary>
    private static void WriteIfAny(Utf8JsonWriter writer, string name, string? value)
    {
        if (!string.IsNullOrWhiteSpace(value)) writer.WriteString(name, value.Trim());
    }

    private static string Describe(int status, string? body)
    {
        if (!string.IsNullOrWhiteSpace(body))
        {
            try
            {
                using var document = JsonDocument.Parse(body);
                var root = document.RootElement;

                if (root.ValueKind == JsonValueKind.Object)
                {
                    foreach (var field in new[] { "error", "message" })
                    {
                        if (root.TryGetProperty(field, out var value)
                            && value.ValueKind == JsonValueKind.String
                            && value.GetString() is { Length: > 0 } text)
                        {
                            return text.Length > 300 ? text[..300] + "…" : text;
                        }
                    }
                }
            }
            catch (JsonException)
            {
                // Not JSON: the status code says enough. Only the parse can throw — every shape is
                // asked before it is read.
                Journal.Note("TranslationPublisher", $"an error body for {status} was not JSON");
            }
        }

        return status switch
        {
            401 => "UGT Website no longer accepts this sign-in. Sign in again.",
            413 => "This translation file is larger than UGT Website accepts.",
            422 => "UGT Website refused the file's contents.",
            429 => "Too many requests to UGT Website. Try again in a moment.",
            _ => $"The server answered {status}.",
        };
    }

    private static string? Text(JsonElement root, string name) =>
        root.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String
            ? value.GetString()
            : null;

    /// <summary>
    /// A boolean the server may not have sent. Null is the answer for absent, never false — a
    /// missing field is a server that predates it, not somebody's decision.
    /// </summary>
    /// <summary>The highest format of file the server says it keeps (`format` of check-uuid); null when it says none, which the socle reads as the format 1.</summary>
    private static int? KeepsFormatOf(JsonElement root) =>
        root.TryGetProperty("format", out var format) && format.ValueKind == JsonValueKind.Number && format.TryGetInt32(out var number) ? number : null;

    private static bool? Flag(JsonElement root, string name) =>
        root.TryGetProperty(name, out var value)
            ? value.ValueKind switch
            {
                JsonValueKind.True => true,
                JsonValueKind.False => false,
                _ => (bool?) null,
            }
            : null;

    /// <summary>The lineage's game (`game`), or null when the server did not say.</summary>
    private static LineageGame? GameOf(JsonElement root)
    {
        if (!root.TryGetProperty("game", out var game) || game.ValueKind != JsonValueKind.Object) return null;
        // ⚠ The kind first, everywhere here: TryGetInt64 on a JSON null THROWS rather than
        // answering false, and an IGDB or RAWG id a card does not hold comes as null.
        if (!game.TryGetProperty("id", out var id) || id.ValueKind != JsonValueKind.Number || !id.TryGetInt64(out var cardId)) return null;
        if (Text(game, "name") is not { } name) return null;

        long? Number(string key) =>
            game.TryGetProperty(key, out var value) && value.ValueKind == JsonValueKind.Number && value.TryGetInt64(out var number) ? number : null;

        // Additive: the card's names in the other stores, shown with its title.
        var otherNames = game.TryGetProperty("other_names", out var names) && names.ValueKind == JsonValueKind.Array
            ? names.EnumerateArray().Where(n => n.ValueKind == JsonValueKind.String).Select(n => n.GetString()!).ToList()
            : null;

        return new LineageGame(cardId, name, Text(game, "steam_id"), Number("igdb_id"), Number("rawg_id"), otherNames);
    }
}
