using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using UnityGameTranslator.Common;
using UnityGameTranslator.Manager.Core.Api;
using UnityGameTranslator.Manager.Core.Extraction;
using UnityGameTranslator.Manager.Core.Extraction.Questions;

/// <summary>
/// THE TRAINING DATA OF UGT'S OWN MODELS (analyse/entrainement-modeles-ugt.md): made of INVENTED texts only (user, 2026-11-28: « il faut qu'on utilise des textes inventé pour nos
/// finetuning »), asked through the chain's own questions, the right answer known because the case was made so.
///
///   --training-phrasebook &lt;server&gt; &lt;model&gt; &lt;out dir&gt; &lt;languages, comma-separated&gt; &lt;themes, comma-separated&gt; &lt;variants&gt;
///       a model invents one phrasebook per language, theme and variant (the shape of <see cref="SourcePhrases"/>), each checked before it is kept; one already written is not asked again.
///   --training-build &lt;out dir&gt;
///       the reading cases of Smart defaults (<see cref="SmartActionCases.Reading"/>) written from every phrasebook kept, with invented engine names, as the JSONL files ModelRoxor reads:
///       d3 (the closed questions, as a decision model is asked them), smart-standalone (every question with a schema), smart-split (the open ones and `wrap`). The last variant of each
///       language and theme is held out for measuring, never trained on.
/// </summary>
internal static class TrainingData
{
    private const string PhrasebookSchema = """
    {"type":"object","properties":{
      "game":{"type":"string"},
      "sentences":{"type":"array","items":{"type":"string"},"minItems":8,"maxItems":8},
      "short":{"type":"array","items":{"type":"string"},"minItems":3,"maxItems":3},
      "names":{"type":"array","items":{"type":"string"},"minItems":8,"maxItems":8},
      "holes":{"type":"array","items":{"type":"string"},"minItems":3,"maxItems":3},
      "holesWord":{"type":"string"},
      "actions":{"type":"array","items":{"type":"string"},"minItems":3,"maxItems":3},
      "actionsWord":{"type":"string"},
      "exclamation":{"type":"string"},
      "items":{"type":"array","items":{"type":"string"},"minItems":4,"maxItems":4},
      "menu":{"type":"array","items":{"type":"string"},"minItems":4,"maxItems":4},
      "terms":{"type":"array","items":{"type":"string"},"minItems":4,"maxItems":4},
      "broken":{"type":"array","items":{"type":"string"},"minItems":4,"maxItems":4},
      "letter":{"type":"string"},
      "sentenceCut":{"type":"string"},
      "slotLine":{"type":"string"},
      "tagLine":{"type":"string"},
      "breakLine":{"type":"string"}},
     "required":["game","sentences","short","names","holes","holesWord","actions","actionsWord","exclamation","items","menu","terms","broken","letter","sentenceCut","slotLine","tagLine","breakLine"]}
    """;

    private static string Instruction(string language, string theme) => $"""
        You write the texts of an ORIGINAL video game that does not exist: {theme}. Every text is written in {language}, as a game made in {language} writes it: natural, idiomatic,
        with the script and punctuation of {language}. Never copy or imitate a real game, its characters or its places: invent them.
        Fill each field:
        - game: the game's title, in {language}.
        - sentences: 8 different sentences a player reads (dialogue, hints, messages), of different lengths.
        - short: 3 short sentences.
        - names: 8 names and single words of the game (characters, places, items, one-word labels).
        - holes: 3 lines of a card or a skill where the game puts numbers: each holds [value1]; one of them also holds [value2]. Write [value1] and [value2] exactly so.
        - holesWord: one ordinary word that stands in the holes lines (not [value1] or [value2]).
        - actions: 3 menu actions with nothing to fill in.
        - actionsWord: one word that stands in the actions.
        - exclamation: one short sound a creature makes, ending with the punctuation that ends a sentence.
        - items: 4 descriptions of items.
        - menu: 4 menu labels, in this order: new game, continue, options, quit.
        - terms: 4 nouns of the game's world.
        - broken: 4 dialogue lines; three of them are two sentences parted by a line break (a real line break in the text).
        - letter: a short letter of 4 or 5 lines; its sentences go on from one line to the next, broken as a narrow column breaks them.
        - sentenceCut: one sentence cut over 3 lines.
        - slotLine: a line that holds {"{0}"} where the game writes a number or a name.
        - tagLine: a line that holds a key or a word between <b> and </b>.
        - breakLine: two short sentences parted by one line break.
        """;

    // ─── phrasebooks ─────────────────────────────────────────────────────────────────────────────────

    public static int Phrasebooks(string[] args)
    {
        string server = args[1], model = args[2], outDir = args[3];
        var languages = args[4].Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        var themes = args[5].Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        int variants = int.Parse(args[6], System.Globalization.CultureInfo.InvariantCulture);
        string folder = Path.Combine(outDir, "phrasebooks");
        Directory.CreateDirectory(folder);
        var probe = new AiServerProbe();
        var testTexts = TestTexts();
        int kept = 0, refused = 0, already = 0;
        foreach (var language in languages)
        {
            string code = Languages.CodeOf(language) ?? throw new ArgumentException("not a language of the catalogue: " + language);
            for (int t = 0; t < themes.Length; t++)
                for (int v = 0; v < variants; v++)
                {
                    string file = Path.Combine(folder, $"{code}-{t:00}-{v}.json");
                    if (File.Exists(file)) { already++; continue; }
                    string? why = null;
                    // two draws at most: a phrasebook that breaks a rule twice is said and left out, never mended by hand
                    for (int draw = 0; draw < 2; draw++)
                    {
                        int seed = StableSeed($"{code}|{t}|{v}|{draw}");
                        var reply = probe.AskStructuredAsync(server, model, Instruction(language, themes[t]), $"Theme: {themes[t]}. Variant {v + 1}: make it different from any other game.",
                            PhrasebookSchema, "none", temperature: 0.9, seed: seed).GetAwaiter().GetResult();
                        if (reply.Reply is null) { why = "no answer: " + reply.Failure?.Body; continue; }
                        var (book, game, problem) = Read(reply.Reply, code, language, testTexts);
                        if (book is null) { why = problem; continue; }
                        File.WriteAllText(file, JsonSerializer.Serialize(new { game, theme = themes[t], book }, new JsonSerializerOptions { WriteIndented = true, Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping }));
                        why = null;
                        break;
                    }
                    if (why is null) { kept++; Console.WriteLine($"KEPT    {code}-{t:00}-{v}"); }
                    else { refused++; Console.WriteLine($"REFUSED {code}-{t:00}-{v}: {why}"); }
                }
        }
        Console.WriteLine($"PHRASEBOOKS kept {kept}, refused {refused}, already written {already}");
        return 0;
    }

    /// <summary>A phrasebook a model wrote, checked against what the cases need of it; null with the reason when one rule is broken.</summary>
    private static (SourcePhrases? Book, string? Game, string? Problem) Read(string reply, string code, string language, HashSet<string> testTexts)
    {
        JsonElement r;
        try { r = JsonDocument.Parse(reply).RootElement.Clone(); }
        catch (JsonException e) { return (null, null, "not JSON: " + e.Message); }
        string S(string n) => r.TryGetProperty(n, out var e) && e.ValueKind == JsonValueKind.String ? e.GetString()!.Trim() : "";
        string[] A(string n) => r.TryGetProperty(n, out var e) && e.ValueKind == JsonValueKind.Array ? e.EnumerateArray().Select(x => x.ValueKind == JsonValueKind.String ? x.GetString()!.Trim() : "").ToArray() : Array.Empty<string>();
        var book = new SourcePhrases(code, language, A("sentences"), A("short"), A("names"), A("holes"), S("holesWord"), A("actions"), S("actionsWord"), S("exclamation"), A("items"), A("menu"),
            A("terms"), A("broken"), S("letter"), S("sentenceCut"), S("slotLine"), S("tagLine"), S("breakLine"));
        string game = S("game");
        string? Problem()
        {
            if (game.Length == 0) return "no title";
            var counts = new (string Name, string[] Got, int Want)[] { ("sentences", book.Sentences, 8), ("short", book.Short, 3), ("names", book.Names, 8), ("holes", book.Holes, 3), ("actions", book.Actions, 3),
                ("items", book.Items, 4), ("menu", book.Menu, 4), ("terms", book.Terms, 4), ("broken", book.Broken, 4) };
            foreach (var (name, got, want) in counts)
            {
                if (got.Length != want) return $"{name}: {got.Length} entries, {want} asked";
                if (got.Any(x => x.Length == 0)) return name + ": an empty entry";
                if (got.Distinct(StringComparer.Ordinal).Count() != got.Length) return name + ": the same entry twice";
            }
            var all = AllTexts(book).Append(game).ToList();
            if (all.Any(t => t.Contains('|') || t.Contains("#line", StringComparison.Ordinal) || t.Contains("\\n", StringComparison.Ordinal))) return "a text holds a bar, « #line » or a written-out line break";
            if (all.FirstOrDefault(testTexts.Contains) is { } shared) return "a text of the test cases: " + shared;
            if (book.Holes.Any(h => !h.Contains("[value1]", StringComparison.Ordinal)) || book.Holes.Count(h => h.Contains("[value2]", StringComparison.Ordinal)) != 1) return "holes: [value1] in each, [value2] in one, asked";
            if (System.Text.RegularExpressions.Regex.Matches(string.Concat(book.Holes), @"\[[^\]]*\]").Any(m => m.Value is not "[value1]" and not "[value2]")) return "holes: another bracket than [value1] and [value2]";
            if (book.HolesWord.Length == 0 || !book.Holes.Any(h => h.Contains(book.HolesWord, StringComparison.Ordinal)) || book.HolesWord.Contains('[')) return "holesWord is not a word of the holes";
            if (book.ActionsWord.Length == 0 || !book.Actions.Any(a => a.Contains(book.ActionsWord, StringComparison.Ordinal))) return "actionsWord is not a word of the actions";
            if (book.Holes.Concat(book.Actions).Concat(book.Sentences).Concat(book.Short).Concat(book.Names).Concat(book.Items).Concat(book.Menu).Concat(book.Terms).Any(t => t.Contains('\n')))
                return "a one-line text holds a line break";
            if (book.Broken.Count(b => b.Count(c => c == '\n') == 1) != 3 || book.Broken.Any(b => b.Count(c => c == '\n') > 1)) return "broken: three lines with one line break asked";
            if (book.Letter.Count(c => c == '\n') is < 3 or > 5) return "letter: 4 or 5 lines asked";
            if (book.SentenceCut.Count(c => c == '\n') != 2) return "sentenceCut: 3 lines asked";
            if (book.BreakLine.Count(c => c == '\n') != 1) return "breakLine: one line break asked";
            if (CountOf(book.SlotLine, "{0}") != 1 || book.SlotLine.Contains('\n')) return "slotLine: {0} once asked";
            if (CountOf(book.TagLine, "<b>") != 1 || CountOf(book.TagLine, "</b>") != 1 || book.TagLine.IndexOf("<b>", StringComparison.Ordinal) > book.TagLine.IndexOf("</b>", StringComparison.Ordinal))
                return "tagLine: one <b>…</b> asked";
            if (book.Exclamation.Length == 0 || book.Exclamation.Contains('\n')) return "exclamation: one line asked";
            if (!book.Sentences[0].Any(char.IsLetter)) return "the first sentence holds no letter";
            return null;
        }
        return Problem() is { } p ? (null, null, p) : (book, game, null);
    }

    private static int CountOf(string text, string part)
    {
        int n = 0;
        for (int at = text.IndexOf(part, StringComparison.Ordinal); at >= 0; at = text.IndexOf(part, at + part.Length, StringComparison.Ordinal)) n++;
        return n;
    }

    private static IEnumerable<string> AllTexts(SourcePhrases b) =>
        b.Sentences.Concat(b.Short).Concat(b.Names).Concat(b.Holes).Concat(b.Actions).Concat(b.Items).Concat(b.Menu).Concat(b.Terms).Concat(b.Broken)
            .Concat(new[] { b.Exclamation, b.Letter, b.SentenceCut, b.SlotLine, b.TagLine, b.BreakLine });

    /// <summary>Every text the test cases show: none of them may enter the training data, or the tests would measure what a model remembers.</summary>
    private static HashSet<string> TestTexts()
    {
        var set = new HashSet<string>(StringComparer.Ordinal);
        foreach (var b in SmartActionPhrases.Sources) foreach (var t in AllTexts(b)) set.Add(t);
        foreach (var t in SmartActionPhrases.Third.Terms) set.Add(t);
        var e = EngineNames.Test;
        foreach (var t in e.Mixed.Concat(e.EngineProps).Concat(e.CodeNames).Concat(e.Sprites).Concat(e.AudioIds).Concat(e.CodeBag).Concat(e.AssetPaths).Concat(e.Triggers)) set.Add(t);
        return set;
    }

    /// <summary>A seed that is the same on every machine and every run (string.GetHashCode is not).</summary>
    private static int StableSeed(string key)
    {
        var hash = System.Security.Cryptography.SHA256.HashData(Encoding.UTF8.GetBytes(key));
        return BitConverter.ToInt32(hash, 0) & 0x7FFFFFFF;
    }

    // ─── engine names ────────────────────────────────────────────────────────────────────────────────

    private static readonly string[] Words =
    {
        "anchor", "beacon", "cargo", "crystal", "drone", "ember", "falcon", "forge", "garden", "glacier", "harbor", "helmet", "island", "jungle", "kettle", "ladder", "meteor", "mirror",
        "nebula", "orchard", "paddle", "quarry", "rocket", "saddle", "signal", "spider", "temple", "thunder", "tunnel", "valley", "violin", "wagon", "whistle", "wizard", "zephyr", "barrel",
        "cabin", "canyon", "comet", "dragon", "engine", "feather", "goblet", "hammer", "lagoon", "magnet", "puppet", "radar", "scroll", "shield", "tower", "turret", "vault", "willow",
    };
    private static readonly string[] Verbs = { "open", "close", "spawn", "fade", "load", "play", "stop", "show", "hide", "enable", "reset", "toggle", "pick", "drop", "fire", "charge" };
    private static readonly string[] Props = { "Speed", "Offset", "Scale", "Tint", "Weight", "Radius", "Delay", "Threshold", "Multiplier", "Intensity", "Range", "Mask", "Blend", "Pivot" };
    private static readonly string[] Roles = { "guard", "merchant", "elder", "pilot", "smith", "captain", "healer", "scout", "baker", "hermit", "ranger", "clerk", "bard", "miner" };

    /// <summary>Engine names made from a seed: the same seed, the same names; never one of the test cases' (<see cref="TestTexts"/>).</summary>
    private static EngineNames Engine(int seed, HashSet<string> testTexts)
    {
        var rnd = new Random(seed);
        string W() => Words[rnd.Next(Words.Length)];
        string Cap(string s) => char.ToUpperInvariant(s[0]) + s[1..];
        string N() => rnd.Next(1, 40).ToString("00", System.Globalization.CultureInfo.InvariantCulture);
        var used = new HashSet<string>(testTexts, StringComparer.Ordinal);
        string Fresh(Func<string> make) { for (int i = 0; ; i++) { var s = make(); if (used.Add(s)) return s; if (i > 1000) throw new InvalidOperationException("no fresh name"); } }
        string[] Many(int n, Func<string> make) => Enumerable.Range(0, n).Select(_ => Fresh(make)).ToArray();
        string Event() => "On" + Cap(W()) + Cap(Verbs[rnd.Next(Verbs.Length)]) + "ed";
        string Path() => rnd.Next(3) switch { 0 => $"UI/Icons/{W()}_{N()}.png", 1 => $"Prefab/{Cap(W())}/{Cap(W())}_{Cap(W())}", _ => $"audio/{W()}_{Verbs[rnd.Next(Verbs.Length)]}" };
        string Scene() => $"scene_{W()}_{N()}";
        string Prop() => rnd.Next(4) switch
        {
            0 => W() + Props[rnd.Next(Props.Length)],
            1 => $"_{Cap(W())}Tex_Texture{Props[rnd.Next(Props.Length)]}",
            2 => $"start{Props[rnd.Next(Props.Length)]}{rnd.Next(2, 4)}D",
            _ => $"{Cap(W())} {Cap(Verbs[rnd.Next(Verbs.Length)])}er",
        };
        string Code() => rnd.Next(4) switch
        {
            0 => $"{W().ToUpperInvariant()}_{Props[rnd.Next(Props.Length)].ToUpperInvariant()}",
            1 => $"{W()}_{Verbs[rnd.Next(Verbs.Length)]}",
            2 => "OnPointer" + Cap(Verbs[rnd.Next(Verbs.Length)]),
            _ => Cap(W()) + Cap(Verbs[rnd.Next(Verbs.Length)]),
        };
        return new EngineNames(
            Mixed: new[] { Fresh(() => $"UI/Icons/{W()}_{N()}.png"), Fresh(Scene), Fresh(Event) },
            EngineProps: Many(8, Prop),
            CodeNames: Many(5, Code),
            Sprites: Many(5, () => $"{W()}_{(rnd.Next(2) == 0 ? N() : Verbs[rnd.Next(Verbs.Length)])}"),
            AudioIds: Many(5, () => rnd.Next(2) == 0 ? $"{W()}_{Verbs[rnd.Next(Verbs.Length)]}_{N()}" : $"ui_{Verbs[rnd.Next(Verbs.Length)]}"),
            CodeBag: Many(7, () => rnd.Next(4) switch { 0 => Path(), 1 => $"Act_{Cap(Verbs[rnd.Next(Verbs.Length)])}{Cap(W())}", 2 => $"UI_words_{rnd.Next(100, 999)}", _ => Event() }),
            AssetPaths: Many(3, Path),
            Triggers: Many(3, () => rnd.Next(2) == 0 ? "Is" + Cap(W()) : Event()),
            Speakers: Enumerable.Range(0, 3).Select(i => Roles[(seed + i * 5) % Roles.Length]).Distinct().Concat(Roles).Distinct().Take(3).ToArray());
    }

    // ─── the cases, as JSONL ─────────────────────────────────────────────────────────────────────────

    public static int Build(string[] args)
    {
        string outDir = args[1];
        var books = Directory.GetFiles(Path.Combine(outDir, "phrasebooks"), "*.json").OrderBy(f => f, StringComparer.Ordinal)
            .Select(f => (File: Path.GetFileNameWithoutExtension(f), Doc: JsonDocument.Parse(File.ReadAllText(f)).RootElement.Clone())).ToList();
        if (books.Count < 3) { Console.WriteLine("BUILD   needs at least three phrasebooks (a source, another language, a third)"); return 1; }
        var parsed = books.Select(b => (b.File, Game: b.Doc.GetProperty("game").GetString()!, Book: b.Doc.GetProperty("book").Deserialize<SourcePhrases>()!)).ToList();
        int maxVariant = parsed.Max(p => int.Parse(p.File[^1..], System.Globalization.CultureInfo.InvariantCulture));
        var testTexts = TestTexts();
        var targets = parsed.Select(p => p.Book.Language).Distinct().ToList();
        Directory.CreateDirectory(Path.Combine(outDir, "train"));
        Directory.CreateDirectory(Path.Combine(outDir, "eval"));

        var writers = new Dictionary<string, StreamWriter>();
        StreamWriter W(string name) => writers.TryGetValue(name, out var w) ? w : writers[name] = new StreamWriter(Path.Combine(outDir, name + ".jsonl"), false, new UTF8Encoding(false)) { NewLine = "\n" };
        var counts = new Dictionary<string, int>();
        void Count(string k) => counts[k] = counts.GetValueOrDefault(k) + 1;
        var options = new JsonSerializerOptions { Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping };
        int longest = 0;

        for (int i = 0; i < parsed.Count; i++)
        {
            var (file, game, book) = parsed[i];
            bool held = file.EndsWith("-" + maxVariant, StringComparison.Ordinal) && maxVariant > 0;
            string part = held ? "eval" : "train";
            // another language for the file to leave out and the table of languages, then a third one's terms: the next phrasebooks of other languages, in a fixed order
            var others = parsed.Skip(i + 1).Concat(parsed.Take(i)).Where(p => p.Book.Code != book.Code).ToList();
            var other = others[0].Book;
            var third = others.First(p => p.Book.Code != other.Code).Book;
            int seed = StableSeed(file);
            var texts = new CaseTexts(game, book, other, (third.Language, third.Terms), Engine(seed, testTexts));
            string target = targets.Where(t => t != book.Language).ElementAt(seed % (targets.Count - 1));
            foreach (var c in SmartActionCases.Reading(texts, target))
            {
                if (c.Judge(c.RightReply) is { } wrong) throw new InvalidOperationException($"{file} [{c.Name}]: the right reply is judged wrong: {wrong}");
                var step = PassSteps.Of(c.Step)!;
                if (c.Schema.Length == 0) { Count("free (left for the teacher)"); continue; }
                var chat = JsonSerializer.Serialize(new { messages = new[] { new { role = "system", content = c.Instruction }, new { role = "user", content = c.Question }, new { role = "assistant", content = c.RightReply } } }, options);
                longest = Math.Max(longest, c.Instruction.Length + c.Question.Length);
                W(part + "/smart-standalone").WriteLine(chat);
                Count(part + " smart-standalone");
                if (!step.Closed) { W(part + "/smart-split").WriteLine(chat); Count(part + " smart-split"); }
                else if (DecisionQuestions.For(c.Step, AskedRoutes.Sent(c.Question), c.Context) is { } d)
                {
                    using var reply = JsonDocument.Parse(c.RightReply);
                    string word = reply.RootElement.GetProperty("answer").GetString()!;
                    JsonNode answer = c.Step == "routing" ? JsonValue.Create(word)! : JsonValue.Create(word == "yes")!;
                    var line = new JsonObject { ["state"] = d.State, ["question"] = d.Question.DeepClone(), ["answer"] = answer };
                    W(part + "/d3").WriteLine(line.ToJsonString(options));
                    Count(part + " d3");
                }
                else Count("closed but no decision question");
            }
        }
        foreach (var w in writers.Values) w.Dispose();
        foreach (var (k, n) in counts.OrderBy(k => k.Key, StringComparer.Ordinal)) Console.WriteLine($"BUILD   {k}: {n}");
        Console.WriteLine($"BUILD   {parsed.Count} phrasebooks, the longest chat question {longest} characters");
        return 0;
    }
}
