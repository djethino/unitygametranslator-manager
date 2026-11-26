using UnityGameTranslator.Common;
using System.Text;
using System.Text.Json;
using UnityGameTranslator.Manager.Core.Extraction.Questions;
using UnityGameTranslator.Manager.Core.GameFiles;

namespace UnityGameTranslator.Manager.Core.Extraction;

/// <summary>What replaying the selection found: the parts the model's recorded answers cut out of the mixed units.</summary>
/// <param name="Log">One block per container: the question as asked and the answer recorded — the form of the prototype's `selection-log.txt`, line ends as LF.</param>
public sealed record SelectionReplay(IReadOnlyList<GameUnit> Parts, int Containers, IReadOnlyList<QuestionNotRecorded> Missing, int DidNotFit, string Log, IReadOnlySet<string>? Asked = null);

/// <summary>What replaying the shaping found: every kept unit, then its shown form and its decoded form when it has them.</summary>
/// <param name="Log">The form of the prototype's `shaping-log.txt`, line ends as LF.</param>
public sealed record ShapingReplay(IReadOnlyList<GameUnit> Units, string Log, int Asked, int Hidden, int Accepted, int Retried, int InventedRefused,
                                   int Decoded, IReadOnlyList<QuestionNotRecorded> Missing, IReadOnlyDictionary<string, ShapingOfUnit>? Each = null);

/// <summary>What the shaping did for ONE unit, for a person to read: whether the model saw something hidden, the transformations kept, and each attempt that was refused with its reason.</summary>
public sealed record ShapingOfUnit(bool Hidden, string? Kept, IReadOnlyList<string> Refused);

/// <summary>What replaying the holes found.</summary>
/// <param name="Log">The form of the prototype's `holes-log.txt`, line ends as LF.</param>
public sealed record HolesReplay(IReadOnlyList<GameUnit> Units, string Log, int Asked, int Found, int NoDigit, int NotInTexts, int TokenPieces, int FormatHoles,
                                 IReadOnlyList<QuestionNotRecorded> Missing);

/// <summary>The routing, then the selection of the mixed units, then the routing of their parts: the units that go on.</summary>
/// <param name="Kept">The units that go on, in order: the whole units kept, then the parts kept.</param>
/// <param name="Unanswered">Units of the routing whose question the record does not hold: they do not go on, and are said.</param>
public sealed record KeptReplay(RoutingReplay Routed, SelectionReplay Selection, RoutingReplay PartsRouted, IReadOnlyList<GameUnit> Kept, IReadOnlyList<GameUnit> ToRoute,
                                IReadOnlyList<string> Unanswered, int CutByCatalogue);

public static partial class ExtractionReplay
{
    // ─── C3: the selection ──────────────────────────────────────────────────────────────────────────

    /// <summary>
    /// For each container of a family seen holding the language, the units the routing REFUSED whole and that can be cut are
    /// shown to the model, which selects the texts; replayed from the recorded answers, by the exact question.
    /// </summary>
    public static SelectionReplay Select(IReadOnlyList<RecordedFamily> families, IReadOnlyList<GameUnit> allUnits, ISet<string> refused, AssetFields assets,
                                         SceneObjects? world, string sourceLanguage, PromptBudget budget, IAnswers<string> record)
    {
        var byContainer = allUnits.GroupBy(u => GameUnits.Container(u.Id)).ToDictionary(g => g.Key, g => g.ToList(), StringComparer.Ordinal);
        var parts = new List<GameUnit>();
        var missing = new List<QuestionNotRecorded>();
        var log = new StringBuilder();
        var askedUnits = new HashSet<string>(StringComparer.Ordinal);
        int containers = 0, didNotFit = 0;
        foreach (var f in families.Where(f => f.Holds != "no"))
            foreach (var container in f.Members.Distinct())
            {
                if (!byContainer.TryGetValue(container, out var us)) continue;
                var cut = us.Where(u => refused.Contains(u.Id) && SelectionQuestion.HasChoice(u, assets, world)).Select(u => u.Id).ToHashSet(StringComparer.Ordinal);
                if (cut.Count == 0) continue;
                // the family the container was first found in (a merged family keeps its parts)
                var own = f.Parts?.FirstOrDefault(p => p.Members.Any(m => m == container)) ?? f;
                string? prompt = SelectionQuestion.Prompt(own, container, sourceLanguage, us, cut, assets, world, budget);
                if (prompt is null) { didNotFit++; continue; }
                containers++;
                askedUnits.UnionWith(cut);
                string answer;
                try { answer = record.Get(prompt); }
                catch (QuestionNotRecorded ex) { missing.Add(ex); continue; }

                log.Append($"=== {container} (answer from the cache)\n{prompt}\n--- answer\n{answer}\n\n");
                var sid = SelectionQuestion.ShortIds(us);
                try
                {
                    using var doc = JsonDocument.Parse(answer);
                    foreach (var s in doc.RootElement.GetProperty("selections").EnumerateArray())
                    {
                        string unit = (s.TryGetProperty("unit", out var un) && un.ValueKind == JsonValueKind.String ? un.GetString() : null)?.TrimSpaces() ?? "";
                        if (sid.TryGetValue(unit, out var u) && cut.Contains(u.Id) && SelectionQuestion.Apply(u, s, assets, world) is { } part && part.Texts.Count < u.Texts.Count)
                            parts.Add(part);
                    }
                }
                catch (JsonException ex) { log.Append($"  [unreadable answer for {container}: {ex.Message}]\n"); }
                catch (KeyNotFoundException ex) { log.Append($"  [unreadable answer for {container}: {ex.Message}]\n"); }
            }
        return new SelectionReplay(parts, containers, missing, didNotFit, log.ToString(), askedUnits);
    }

    /// <summary>
    /// The routing with its three exits, replayed: all and some go on; a unit answered "some" that can be cut is handed to the
    /// selection, whose parts are routed in their turn and replace it.
    /// </summary>
    public static KeptReplay Kept(IReadOnlyList<GameUnit> allUnits, IReadOnlyList<RecordedFamily> families, AssetFields assets, SceneObjects? world, string sourceLanguage,
                                  PromptBudget budget, IAnswers<IReadOnlyList<string>> routes, IAnswers<string> selections)
    {
        var toRoute = ToRoute(allUnits, families);
        var routed = Route(toRoute, allUnits, world, sourceLanguage, routes);
        var unanswered = toRoute.Where(u => !routed.Answers.ContainsKey(u.Id)).Select(u => u.Id).ToList();
        var kept = toRoute.Where(u => routed.Kept(u.Id)).ToList();

        // a unit the routing found mixed, that can be cut
        var cuttable = toRoute.Where(u => routed.Why(u.Id, sourceLanguage) == "mixed" && SelectionQuestion.HasChoice(u, assets, world)).ToList();
        var byContainer = allUnits.GroupBy(u => GameUnits.Container(u.Id)).ToDictionary(g => g.Key, g => g.ToList(), StringComparer.Ordinal);
        int byCatalogue = cuttable.Count(u => SelectionQuestion.LanguageCut(u, byContainer.GetValueOrDefault(GameUnits.Container(u.Id)) ?? new List<GameUnit>(), assets) != null);
        var refused = cuttable.Select(u => u.Id).ToHashSet(StringComparer.Ordinal);

        var selection = Select(families, allUnits, refused, assets, world, sourceLanguage, budget, selections);
        var partsRouted = Route(selection.Parts, allUnits, world, sourceLanguage, routes);
        // the whole unit is replaced by the parts cut out of it
        foreach (var whole in kept.Where(u => refused.Contains(u.Id) && selection.Parts.Any(p => p.Id.StartsWith(u.Id + "|", StringComparison.Ordinal))).ToList()) kept.Remove(whole);
        kept.AddRange(selection.Parts.Where(p => partsRouted.Kept(p.Id)));
        return new KeptReplay(routed, selection, partsRouted, kept, toRoute, unanswered, byCatalogue);
    }

    // ─── C4: what the player sees ───────────────────────────────────────────────────────────────────

    /// <summary>
    /// Every kept unit as the player sees it: the stored form stays, and a shown form is ADDED beside it when the model's recorded
    /// transforms run and write nothing the game does not store. A text whose escapes are written out is also kept decoded.
    /// </summary>
    /// <param name="hiddenAnswers">Answers the closed question « anything the player would not see? ».</param>
    /// <param name="transformAnswers">Answers the question that asks for the transformations (another instruction, another schema); the same source as <paramref name="hiddenAnswers"/> when none is given — a record keeps both.</param>
    public static ShapingReplay Shape(IReadOnlyList<GameUnit> kept, IAnswers<string> hiddenAnswers, IAnswers<string>? transformAnswers = null)
    {
        var result = new List<GameUnit>();
        var missing = new List<QuestionNotRecorded>();
        var log = new StringBuilder();
        var each = new Dictionary<string, ShapingOfUnit>(StringComparer.Ordinal);
        int asked = 0, hidden = 0, retried = 0, accepted = 0, inventedRefused = 0;

        string? Reply(IAnswers<string> record, string question)
        {
            try { return record.Get(question); }
            catch (QuestionNotRecorded ex) { missing.Add(ex); return null; }
        }
        static bool Yes(string? reply) => reply is not null && YesNo.Of(reply) == ShapingAnswer.Yes;

        // 🔴 every « anything hidden? » first, then the transformations: the two are often asked of two models (a decision model answers the yes/no, a general model writes
        // the transforms), and asked unit by unit the server swapped models twice per unit with hidden parts (user, 2026-11-26). The answers are recorded by question,
        // so the order changes no answer.
        var hiddenOf = new Dictionary<string, bool>(StringComparer.Ordinal);
        foreach (var u in kept)
        {
            asked++;
            hiddenOf[u.Id] = Yes(Reply(hiddenAnswers, ShapingQuestion.HiddenPartsQuestion(ShapingQuestion.Facts(u))));
        }

        foreach (var u in kept)
        {
            string facts = ShapingQuestion.Facts(u);
            bool hasHidden = hiddenOf[u.Id];
            log.Append($"=== {u.Id}\n{facts}hidden parts: {(hasHidden ? "yes" : "no")}\n");
            // The stored form stays, whatever follows: the shown form is ADDED beside it, never in its place.
            result.Add(u);
            if (!hasHidden) { each[u.Id] = new ShapingOfUnit(false, null, Array.Empty<string>()); continue; }
            hidden++;
            string ask = ShapingQuestion.TransformsQuestion(facts);
            List<TextTransform>? ts = null;
            var refusedAttempts = new List<string>();
            // A second attempt only when the first cannot run (unreadable, or a pattern that fails) or writes text the game does not store.
            for (int attempt = 1; attempt <= 2 && ts == null; attempt++)
            {
                string? reply = Reply(transformAnswers ?? hiddenAnswers, ask);
                if (reply is null) break;
                var cand = TextTransforms.Read(reply, out string? problem);
                if (cand == null) { log.Append($"attempt {attempt}: unreadable transforms ({problem})\n"); refusedAttempts.Add($"attempt {attempt}: not readable ({problem})"); continue; }
                var shown = ShapingQuestion.Shown(u, cand, out string? failure);
                if (shown == null) { log.Append($"attempt {attempt}: {failure}\n"); refusedAttempts.Add($"attempt {attempt}: {JsonText.Transforms(cand)} could not run ({failure})"); ask += ShapingQuestion.CouldNotRun(failure!); continue; }
                if (ShapingQuestion.Invents(u, cand) is string invented)
                {
                    log.Append($"attempt {attempt}: refused, writes text the game does not store: {invented}\n  {JsonText.Transforms(cand)}\n");
                    refusedAttempts.Add($"attempt {attempt}: {JsonText.Transforms(cand)} refused, it writes text the game does not store ({invented})");
                    ask += ShapingQuestion.Invented(invented);
                    inventedRefused++;
                    continue;
                }
                log.Append($"attempt {attempt}: {JsonText.Transforms(cand)}\n{ShapingQuestion.Pairs(u, cand)}\n");
                ts = cand;
                if (attempt == 2) retried++;
            }
            each[u.Id] = new ShapingOfUnit(true, ts is null ? null : JsonText.Transforms(ts), refusedAttempts);
            if (ts == null) { log.Append("stored form only: no transforms could run\n"); continue; }
            accepted++;
            var texts = ShapingQuestion.Shown(u, ts, out _)!;
            result.Add(new GameUnit { Id = u.Id + "|shown", Texts = texts, Path = texts.Select(_ => "").ToList(), Last = texts.Select(_ => "").ToList(), Asset = texts.Select(_ => -1).ToList() });
        }

        // A text whose escapes are WRITTEN OUT (`\n`, `\t`, `\"`) is also kept decoded — a fact of the escape convention,
        // asked of nobody, ADDED beside the stored form.
        int decoded = 0;
        foreach (var u in kept)
        {
            var texts = u.Texts.Select(TextTransforms.Unescape).Where((d, i) => d != u.Texts[i]).ToList();
            if (texts.Count == 0) continue;
            decoded += texts.Count;
            result.Add(new GameUnit { Id = u.Id + "|unescaped", Texts = texts, Path = texts.Select(_ => "").ToList(), Last = texts.Select(_ => "").ToList(), Asset = texts.Select(_ => -1).ToList() });
        }
        return new ShapingReplay(result, log.ToString(), asked, hidden, accepted, retried, inventedRefused, decoded, missing, each);
    }

    // ─── C6: the holes the game fills with a number ─────────────────────────────────────────────────

    /// <summary>
    /// For each unit, the pieces the game fills with a number (the model's recorded answer), checked here and replaced. The
    /// game's tokens are an INPUT: what the code replaces with a name is no number.
    /// </summary>
    public static HolesReplay Holes(IReadOnlyList<GameUnit> shown, IReadOnlyList<string> gameTokens, IAnswers<string> record)
    {
        var result = new List<GameUnit>();
        var missing = new List<QuestionNotRecorded>();
        var log = new StringBuilder();
        int asked = 0, found = 0, noDigit = 0, notIn = 0, tokens = 0, format = 0;
        foreach (var u in shown)
        {
            string question = HolesQuestion.Of(u);
            string reply;
            try { reply = record.Get(question); }
            catch (QuestionNotRecorded ex)
            {
                missing.Add(ex);
                result.Add(u);
                continue;
            }
            asked++;
            var filled = HolesQuestion.Fill(u, reply, gameTokens);
            if (filled is null) { log.Append($"=== {u.Id}: unreadable answer\n"); result.Add(u); continue; }
            log.Append(filled.Log).Append('\n');
            found += filled.Numbers; noDigit += filled.NoDigit; notIn += filled.NotInTexts; tokens += filled.TokenPieces; format += filled.FormatHoles;
            result.Add(filled.Unit);
        }
        return new HolesReplay(result, log.ToString(), asked, found, noDigit, notIn, tokens, format, missing);
    }
}

/// <summary>What a model answered to a yes or no question, read: an answer that is not one is its own outcome, never taken for a no.</summary>
public enum ShapingAnswer
{
    Yes,
    No,
    Unreadable,
}


/// <summary>Reads a yes or no answer.</summary>
public static class YesNo
{
    public static ShapingAnswer Of(string reply)
    {
        try
        {
            using var d = JsonDocument.Parse(reply);
            if (!d.RootElement.TryGetProperty("answer", out var a) || a.ValueKind != JsonValueKind.String) return ShapingAnswer.Unreadable;
            return UnityGameTranslator.Common.Ascii.Lower(UnityGameTranslator.Common.Spaces.TrimSpaces(a.GetString() ?? "")) switch { "yes" => ShapingAnswer.Yes, "no" => ShapingAnswer.No, _ => ShapingAnswer.Unreadable };
        }
        catch (JsonException) { return ShapingAnswer.Unreadable; }
    }
}

/// <summary>Text written the way the prototype's logs write it, to be set beside them.</summary>
public static class JsonText
{
    /// <summary>A list of transforms as JSON — the properties in the order of the type, a missing one as null, strings escaped as Newtonsoft.Json does (not beyond ASCII).</summary>
    public static string Transforms(IReadOnlyList<TextTransform> list)
    {
        var sb = new StringBuilder("[");
        for (int i = 0; i < list.Count; i++)
        {
            if (i > 0) sb.Append(',');
            sb.Append("{\"op\":").Append(Quote(list[i].Op)).Append(",\"pattern\":").Append(Quote(list[i].Pattern)).Append(",\"with\":").Append(Quote(list[i].With)).Append('}');
        }
        return sb.Append(']').ToString();
    }

    /// <summary>
    /// The text a quoted JSON string stands for. Read by hand, not by a JSON reader: a game's literal may hold a lone surrogate
    /// (half of a pair), which <see cref="Quote"/> leaves as it is and which a UTF-8 reader refuses.
    /// </summary>
    public static string Unquote(string quoted)
    {
        if (quoted.Length < 2 || quoted[0] != '"' || quoted[^1] != '"') throw new FormatException("not a quoted string: " + quoted);
        var sb = new StringBuilder(quoted.Length);
        for (int i = 1; i < quoted.Length - 1; i++)
        {
            char c = quoted[i];
            if (c != '\\') { sb.Append(c); continue; }
            if (++i >= quoted.Length - 1) throw new FormatException("a quoted string ends on a backslash");
            switch (quoted[i])
            {
                case '"': sb.Append('"'); break;
                case '\\': sb.Append('\\'); break;
                case '/': sb.Append('/'); break;
                case 'n': sb.Append('\n'); break;
                case 'r': sb.Append('\r'); break;
                case 't': sb.Append('\t'); break;
                case 'b': sb.Append('\b'); break;
                case 'f': sb.Append('\f'); break;
                case 'u':
                    if (i + 4 >= quoted.Length || !int.TryParse(quoted.AsSpan(i + 1, 4), System.Globalization.NumberStyles.HexNumber, System.Globalization.CultureInfo.InvariantCulture, out int code))
                        throw new FormatException("a quoted string holds a broken \\u escape");
                    sb.Append((char)code);
                    i += 4;
                    break;
                default: throw new FormatException("a quoted string holds an unknown escape \\" + quoted[i]);
            }
        }
        return sb.ToString();
    }

    /// <summary>A string as JSON writes it: quoted, `"` `\` and control characters escaped, nothing beyond ASCII; `null` for none.</summary>
    public static string Quote(string? s)
    {
        if (s is null) return "null";
        var sb = new StringBuilder("\"");
        foreach (char c in s)
        {
            switch (c)
            {
                case '"': sb.Append("\\\""); break;
                case '\\': sb.Append("\\\\"); break;
                case '\n': sb.Append("\\n"); break;
                case '\r': sb.Append("\\r"); break;
                case '\t': sb.Append("\\t"); break;
                case '\b': sb.Append("\\b"); break;
                case '\f': sb.Append("\\f"); break;
                default:
                    if (c < ' ' || c == '\u0085' || c == '\u2028' || c == '\u2029') sb.Append("\\u").Append(((int)c).ToString("x4"));
                    else sb.Append(c);
                    break;
            }
        }
        return sb.Append('"').ToString();
    }
}
