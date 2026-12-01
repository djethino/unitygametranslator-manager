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
        // theme by theme, then variant, then language: a run stopped early still holds every language
        for (int t = 0; t < themes.Length; t++)
            for (int v = 0; v < variants; v++)
                foreach (var language in languages)
                {
                    string code = Languages.CodeOf(language) ?? throw new ArgumentException("not a language of the catalogue: " + language);
                    string file = Path.Combine(folder, $"{code}-{t:00}-{v}.json");
                    if (File.Exists(file)) { already++; continue; }
                    string? why = null;
                    // three draws at most, each told why the one before was refused: a phrasebook that still breaks a rule is said and left out, never mended by hand
                    for (int draw = 0; draw < 3; draw++)
                    {
                        int seed = StableSeed($"{code}|{t}|{v}|{draw}");
                        string ask = $"Theme: {themes[t]}. Variant {v + 1}: make it different from any other game." + (why is null ? "" : $" A first attempt was refused: {why}. Do not make that mistake.");
                        var reply = probe.AskStructuredAsync(server, model, Instruction(language, themes[t]), ask, PhrasebookSchema, "none", temperature: 0.9, seed: seed).GetAwaiter().GetResult();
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
        return Check(book, game, testTexts) is { } p ? (null, null, p) : (book, game, null);
    }

    /// <summary>What a phrasebook breaks of the rules the cases need, or null: run on a model's reply, and again on the phrasebooks kept when a rule is added (--training-phrasebook-recheck).</summary>
    private static string? Check(SourcePhrases book, string game, HashSet<string> testTexts)
    {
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
            // a SENTENCE of the tests in the training data would be remembered; a menu's « Continue » or a short name met in both is the language's own word, and stays
            if (all.Except(book.Menu).FirstOrDefault(t => t.Length >= 12 && testTexts.Contains(t)) is { } shared) return "a text of the test cases: " + shared;
            if (book.Holes.Any(h => !h.Contains("[value1]", StringComparison.Ordinal)) || !book.Holes.Any(h => h.Contains("[value2]", StringComparison.Ordinal))) return "holes: [value1] in each line and [value2] in one of them, asked";
            if (System.Text.RegularExpressions.Regex.Matches(string.Concat(book.Holes), @"\[[^\]]*\]").Any(m => m.Value is not "[value1]" and not "[value2]")) return "holes: another bracket than [value1] and [value2]";
            // the two words only make the WRONG replies of the cases (a piece that is no slot), which the training data does not use: a word inflected otherwise in the lines is right too
            if (book.HolesWord.Length == 0 || book.HolesWord.Contains('[') || book.HolesWord.Contains('\n')) return "holesWord: one word asked";
            if (book.ActionsWord.Length == 0 || book.ActionsWord.Contains('\n')) return "actionsWord: one word asked";
            if (book.Holes.Concat(book.Actions).Concat(book.Sentences).Concat(book.Short).Concat(book.Names).Concat(book.Items).Concat(book.Menu).Concat(book.Terms).Any(t => t.Contains('\n')))
                return "a one-line text holds a line break";
            if (book.Broken.Count(b => b.Contains('\n')) < 2) return "broken: at least two lines with a line break asked";
            if (book.Letter.Count(c => c == '\n') is < 2 or > 6) return "letter: 3 to 7 lines asked";
            if (book.SentenceCut.Count(c => c == '\n') != 2) return "sentenceCut: 3 lines asked";
            if (book.BreakLine.Count(c => c == '\n') != 1) return "breakLine: one line break asked";
            if (CountOf(book.SlotLine, "{0}") != 1 || book.SlotLine.Contains('\n')) return "slotLine: {0} once asked";
            if (CountOf(book.TagLine, "<b>") != 1 || CountOf(book.TagLine, "</b>") != 1 || book.TagLine.IndexOf("<b>", StringComparison.Ordinal) > book.TagLine.IndexOf("</b>", StringComparison.Ordinal))
                return "tagLine: one <b>…</b> asked";
            if (book.Exclamation.Length == 0 || book.Exclamation.Contains('\n')) return "exclamation: one line asked";
            if (!book.Sentences[0].Any(char.IsLetter)) return "the first sentence holds no letter";
            // the markers the phrasebook is asked to hold are written in Latin letters and glued to the words around them (« و[value2] », « <b>فجر</b> »): taken out first
            static string Bare(string t) => t.Replace("[value1]", " ").Replace("[value2]", " ").Replace("<b>", " ").Replace("</b>", " ").Replace("{0}", " ");
            if (all.SelectMany(t => Bare(t).Split(new[] { ' ', '\n', '\u00A0' }, StringSplitOptions.RemoveEmptyEntries)).FirstOrDefault(MixesAlphabets) is { } mixed)
                return "a word mixes two alphabets: " + mixed;
            return null;
        }
    }

    /// <summary>
    /// Whether one word holds letters of two scripts that a word never mixes (a Latin « o » inside a Greek word, met in the generated phrasebooks). The scripts whose words do mix are
    /// left aside (<see cref="Glued"/>).
    /// </summary>
    private static bool MixesAlphabets(string word)
    {
        // two letters SIDE BY SIDE in two scripts: a hyphen, a maqaf or a bracket between them makes a word of each (« ה־X7 », « 흑염(Black-Flame) »); a mark belongs to the letter before it
        string? before = null;
        for (int i = 0; i < word.Length; i++)
        {
            int cp = char.IsHighSurrogate(word[i]) && i + 1 < word.Length && char.IsLowSurrogate(word[i + 1]) ? char.ConvertToUtf32(word[i], word[++i]) : word[i];
            string? script = Writing.ScriptOfLetter(cp);
            if (script is null) { if (!UnicodeCategories.IsMark(cp)) before = null; continue; }
            if (before is not null && before != script && !Glued(before, script)) return true;
            before = script;
        }
        return false;
    }

    /// <summary>Scripts whose letters do stand side by side in one word: Han and kana (取引所まで), Han and Hangul, and Latin next to them (Tシャツ, a Korean particle after « kg »: « 3kg야 »).</summary>
    private static bool Glued(string a, string b)
    {
        static bool East(string s) => s is "Hani" or "Hira" or "Kana" or "Hang";
        return (East(a) && East(b)) || (a == "Latn" && East(b)) || (b == "Latn" && East(a));
    }

    /// <summary>--training-phrasebook-recheck &lt;out dir&gt;: the phrasebooks kept, checked again against today's rules; a broken one is moved to `phrasebooks-refused/` (never deleted), and a run of --training-phrasebook writes it again.</summary>
    public static int Recheck(string[] args)
    {
        string outDir = args[1], refused = Path.Combine(outDir, "phrasebooks-refused");
        var testTexts = TestTexts();
        int moved = 0, kept = 0;
        foreach (var f in Directory.GetFiles(Path.Combine(outDir, "phrasebooks"), "*.json").OrderBy(f => f, StringComparer.Ordinal))
        {
            var doc = JsonDocument.Parse(File.ReadAllText(f)).RootElement;
            var book = doc.GetProperty("book").Deserialize<SourcePhrases>()!;
            if (Check(book, doc.GetProperty("game").GetString()!, testTexts) is { } why)
            {
                Directory.CreateDirectory(refused);
                File.Move(f, Path.Combine(refused, Path.GetFileName(f)), true);
                moved++;
                Console.WriteLine($"MOVED   {Path.GetFileNameWithoutExtension(f)}: {why}");
            }
            else kept++;
        }
        Console.WriteLine($"RECHECK kept {kept}, moved {moved}");
        return 0;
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
        foreach (var t in e.Mixed.Concat(e.EngineProps).Concat(e.CodeNames).Concat(e.Sprites).Concat(e.AudioIds).Concat(e.CodeBag).Concat(e.AssetPaths).Concat(e.Triggers)
                     .Concat(e.Expressions).Concat(e.Enums).Concat(e.Readable.SelectMany(r => r.Words)).Concat(e.Unread.SelectMany(r => r.Words))) set.Add(t);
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
            Speakers: Enumerable.Range(0, 3).Select(i => Roles[(seed + i * 5) % Roles.Length]).Distinct().Concat(Roles).Distinct().Take(3).ToArray(),
            // every kind of place for every kind of text: a place must never tell the answer (a code library is not always « none », a text component not always « all »)
            RoutingPlaces: Enumerable.Range(0, 7).Select(_ => Place(rnd, W, Cap)).ToArray(),
            CodeAssembly: Pick(rnd, "Assembly-CSharp.dll", "Assembly-CSharp-firstpass.dll", "Plugins.dll", Cap(W()) + ".Core.dll", Cap(W()) + "Game.dll", "Game.Runtime.dll"),
            CodeCalls: new[]
            {
                $"call {Pick(rnd, "Ui", "DialogueBox", "Popup", "Toast", Cap(W()) + "View")}::{Pick(rnd, "Show", "Display", "Print", "Say")}{Pick(rnd, "Message", "Text", "Line", "")}",
                $"call {Pick(rnd, "Hud", "Header", "Banner", "Panel", Cap(W()) + "Screen")}::Set{Pick(rnd, "Title", "Caption", "Header", "Label")}",
                $"call {Pick(rnd, "Object::op_Implicit", "String::Concat", "List::Add", "Dictionary::set_Item", Cap(W()) + "Registry::Register")}",
                $"call {Pick(rnd, "Assets", "Resources", "Addressables", "Bundle")}::{Pick(rnd, "Load", "LoadAsync", "Instantiate", "Get")}",
                $"call {Pick(rnd, "Animator", "Anim", "Fx", "Tween")}::{Pick(rnd, "SetTrigger", "Play", "CrossFade", "SetBool")}",
            },
            Expressions: Many(5, () => rnd.Next(3) == 0 ? $"{Moods[rnd.Next(Moods.Length)]}_{Pick(rnd, "alt", "no_arms", "serious", "2", "talk")}" : Moods[rnd.Next(Moods.Length)]),
            ExpressionPlace: $"component: {Pick(rnd, "CharacterPortrait", "DialogueActor", "EmoteController", "FaceSprite", Cap(W()) + "Portrait")}, field: {Pick(rnd, "m_Expression", "expression", "mood", "faceState", "emote")}, on {rnd.Next(3, 30)} objects",
            Enums: Many(5, () => Cap(Pick(rnd, "light", "heavy", "deep", "morning", "night", "blood", "frozen", "golden", "silent")) + Cap(W())),
            EnumPlace: $"component: {Cap(W())}{Pick(rnd, "System", "Controller", "Manager", "Zone")}, field: {Pick(rnd, "m_CurrentState", "state", "mode", "m_Phase", "kind")}, on {rnd.Next(2, 20)} objects",
            // the same four cases as the tests (EngineNames.Test.Readable), in the same order: their names are the tests', their words and places invented. A few readable
            // words and one or two of the code's ids, mixed: the place keeps them (« some »)
            Readable: EngineNames.Test.Readable.Select((r, i) =>
            {
                var pool = ReadablePools[i].Where(w => !used.Contains(w)).ToArray();
                // two or three ids among three to five words: « some » beyond doubt, never « nearly all »
                var words = pool.OrderBy(_ => rnd.Next()).Take(rnd.Next(3, 6)).ToList();
                foreach (var _ in Enumerable.Range(0, rnd.Next(2, 4))) words.Insert(rnd.Next(words.Count + 1), Fresh(Code));
                string place = $"string literals of the code: {Pick(rnd, "Assembly-CSharp.dll", "Game.Runtime.dll", Cap(W()) + ".Core.dll")}, used by: {Cap(W())}{ReadableUsers[i][rnd.Next(ReadableUsers[i].Length)]}";
                return (r.Name, place, words.ToArray());
            }).ToArray(),
            // their counterpart (EngineNames.Test.Unread, same order): five or six short words no player reads, from the case's pool, in an invented place of the same kind
            Unread: EngineNames.Test.Unread.Select((r, i) =>
            {
                var words = UnreadPools[i].Where(w => !used.Contains(w)).OrderBy(_ => rnd.Next()).Take(rnd.Next(5, 7)).ToArray();
                int objects = rnd.Next(1, 4);
                string place = i == 2
                    ? $"component: {Pick(rnd, "SharedTableData", "LocalizationTable", Cap(W()) + "Strings")}, field: {Pick(rnd, "m_Entries.Array[*].m_Key", "keys[*]", "m_TermNames")}, on {objects} object{(objects == 1 ? "" : "s")}"
                    : $"string literals of the code: {UnreadAssemblies[i][rnd.Next(UnreadAssemblies[i].Length)]}, used by: {UnreadUsers[i][rnd.Next(UnreadUsers[i].Length)]}";
                return (r.Name, place, words);
            }).ToArray());
    }

    /// <summary>Short words no player reads, per case of <see cref="EngineNames.Unread"/> in its order: format letters and HTTP words, culture names, localisation keys, field names.</summary>
    private static readonly string[][] UnreadPools =
    {
        new[] { "yyyy", "yy", "MM", "dd", "HH", "mm", "ss", "fff", "HH:mm", "yyyy-MM-dd", "tt", "zzz", "GET", "POST", "PUT", "DELETE", "HEAD", "Content-Type", "Accept", "Authorization",
                "Host", "User-Agent", "gzip", "chunked", "keep-alive", "utf-8", "application/json", "text/plain" },
        new[] { "en-US", "en-GB", "fr-FR", "de-DE", "es-ES", "it-IT", "pt-BR", "pt-PT", "ru-RU", "ja-JP", "ko-KR", "zh-Hans", "zh-Hant", "zh-CN", "zh-TW", "pl-PL", "tr-TR", "nl-NL",
                "sv-SE", "cs-CZ", "invariant", "neutral" },
        new[] { "PressContinue", "AllTypes", "look_smoothing", "menu.quit", "ui_back", "sensitivity", "MENU_START", "OPT_SOUND_VOL", "DLG_INTRO_01", "hud.ammo", "settings.vsync",
                "TutorialStep3", "item_desc_potion", "btn_confirm", "title_main", "QuestLog_Header", "ui.inventory.empty", "credits_roll" },
        new[] { "id", "slot", "value", "items", "count", "type", "name", "version", "data", "key", "level", "flags", "created", "owner", "x", "y", "z", "seed", "hash", "list" },
    };
    private static readonly string[][] UnreadAssemblies =
    {
        new[] { "System.Net.Http.dll", "System.dll", "Newtonsoft.Json.dll", "mscorlib.dll" },
        new[] { "mscorlib.dll", "System.Globalization.dll", "Unity.Localization.dll" },
        Array.Empty<string>(),
        new[] { "Assembly-CSharp.dll", "Newtonsoft.Json.dll", "Game.Runtime.dll" },
    };
    private static readonly string[][] UnreadUsers =
    {
        new[] { "HttpHeaders::TryParse", "DateTime::ToString", "WebRequest::set_Method", "Formatter::Format" },
        new[] { "CultureInfo::GetCultureInfo", "Locale::FromCode", "CultureData::Lookup" },
        Array.Empty<string>(),
        new[] { "SaveReader::ReadProperty", "JsonReader::Read", "Profile::Deserialize", "Settings::Load" },
    };

    /// <summary>The words a player reads, per case of <see cref="EngineNames.Readable"/> in its order: key names, compass points, units of time, language names (each in its own language).</summary>
    private static readonly string[][] ReadablePools =
    {
        new[] { "Backspace", "Tab", "Enter", "Esc", "Space", "Del", "Ins", "Home", "End", "PgUp", "PgDn", "F1", "F2", "F3", "F4", "F5", "F6", "F7", "F8", "F9", "F10", "F11", "F12",
                "(A)", "(B)", "(X)", "(Y)", "LMB", "RMB", "MMB", "Shift", "Ctrl", "Alt", "Caps Lock", "Num +", "Up", "Down", "Left", "Right", "LB", "RB", "LT", "RT", "Start", "Select" },
        new[] { "N", "NNE", "NE", "ENE", "E", "ESE", "SE", "SSE", "S", "SSW", "SW", "WSW", "W", "WNW", "NW", "NNW" },
        new[] { "seconds", "minutes", "hours", "days", "weeks", "months", "years", "sec", "min", "hr", "ms", "second", "minute", "hour", "day", "week" },
        new[] { "English", "Français", "Deutsch", "Español", "Italiano", "Português", "Русский", "日本語", "한국어", "简体中文", "繁體中文", "Polski", "Türkçe", "Čeština", "Nederlands",
                "Svenska", "Українська", "Tiếng Việt", "ไทย", "العربية", "עברית", "हिन्दी", "Bahasa Indonesia" },
    };

    /// <summary>What uses those words in the code, per case: a class name is put before it.</summary>
    private static readonly string[][] ReadableUsers =
    {
        new[] { "Input::KeyToCaption", "Bindings::GetKeyLabel", "Controls::DisplayName", "Prompt::ButtonText" },
        new[] { "Map::SetHeading", "Compass::Label", "Radar::Direction", "Wind::ShowBearing" },
        new[] { "Timer::Format", "Duration::ToText", "Cooldown::Label", "Clock::Unit" },
        new[] { "Settings::AddLanguage", "Options::LanguageName", "Locale::DisplayName", "Menu::LanguageLabel" },
    };

    private static readonly string[] Moods = { "happy", "angry", "tired", "smug", "worried", "laugh", "sigh", "blush", "gasp", "pout", "glare", "cry", "wink", "nervous", "calm" };

    private static string Pick(Random rnd, params string[] choices) => choices[rnd.Next(choices.Length)];

    private static readonly string[] Components = { "UnityEngine.UI.Text", "TMPro.TextMeshProUGUI", "TMPro.TextMeshPro", "UnityEngine.TextMesh" };
    private static readonly string[] Suffixes = { "Data", "View", "Entry", "Panel", "Node", "Config", "Info", "Table", "Asset", "Def" };
    private static readonly string[] Fields = { "m_Text", "text", "m_description", "m_title", "label", "line", "displayName", "m_Name", "tooltip", "body", "m_id", "key" };

    /// <summary>A place as the chain writes it (<see cref="UnityGameTranslator.Manager.Core.GameFiles.GameUnits.Location"/>), of any kind: a component's field, the code's strings, a file.</summary>
    private static string Place(Random rnd, Func<string> w, Func<string, string> cap)
    {
        string cls = rnd.Next(3) == 0 ? Components[rnd.Next(Components.Length)] : cap(w()) + Suffixes[rnd.Next(Suffixes.Length)];
        string id = rnd.Next(5) switch
        {
            0 or 1 => $"field:{cls}:{Fields[rnd.Next(Fields.Length)]}",
            2 => $"code:{Pick(rnd, "Assembly-CSharp.dll", "Plugins.dll", cap(w()) + ".Core.dll")}|{Pick(rnd, "no call", $"call {cap(w())}::{cap(w())}", "call UnityEngine.Debug::Log")}",
            3 => $"textasset:{cap(w())}{Suffixes[rnd.Next(Suffixes.Length)]}|{Pick(rnd, "entries[*].text", "lines[*]", "data[*].name", "items[*].desc", "rows[*].value")}",
            _ => $"textasset:{cap(w())}_{w()}.txt",
        };
        string at = UnityGameTranslator.Manager.Core.GameFiles.GameUnits.Location(new UnityGameTranslator.Manager.Core.GameFiles.GameUnit { Id = id });
        return id.StartsWith("field:", StringComparison.Ordinal) && rnd.Next(2) == 0 ? at + $", on {rnd.Next(2, 40)} objects" : at;
    }

    // ─── runtime: a line of the game translated the mod's way ────────────────────────────────────────

    /// <summary>
    /// --training-runtime-eval &lt;out dir&gt; &lt;server&gt; &lt;model&gt; &lt;effort: none | recommended&gt; [lines at most]: the lines of the phrasebooks held out of training (the last
    /// variant), each with the target the generation asked (`runtime-done.tsv`), translated by the model through the mod's own path (<see cref="LineTranslation.AskModel"/>). Says what
    /// the socle saw: accepted at the first request, accepted after a correction, repaired by the socle, failed — per target. The socle checks the markers (placeholders, line
    /// breaks, tags), never the language nor the meaning: « accepted » is « the game shows it whole », not « it is well translated ». A judge model, when given ([judge]),
    /// then reads every accepted translation against its source (<see cref="Faithful"/>: target language, nothing left out, nothing added) — after the model is done, so that
    /// the two are never on the graphics card together.
    /// </summary>
    public static int RuntimeEvaluate(string[] args)
    {
        string outDir = args[1], server = args[2], model = args[3], effort = args[4];
        int most = args.Length > 5 ? int.Parse(args[5], System.Globalization.CultureInfo.InvariantCulture) : int.MaxValue;
        string? judge = args.Length > 6 ? args[6] : null;
        var accepted = new List<(string Text, string Translation, string Source, string Target, string Line)>();
        var books = Directory.GetFiles(Path.Combine(outDir, "phrasebooks"), "*.json").ToDictionary(Path.GetFileNameWithoutExtension, f => f, StringComparer.Ordinal);
        int maxVariant = books.Keys.Max(f => int.Parse(f[^1..], System.Globalization.CultureInfo.InvariantCulture));
        var asked = File.ReadLines(Path.Combine(outDir, "runtime-done.tsv")).Select(l => l.Split('\t'))
            .Where(p => p.Length == 3 && p[0].EndsWith("-" + maxVariant, StringComparison.Ordinal) && books.ContainsKey(p[0])).ToList();
        // spread over every phrasebook when a measure takes fewer lines than there are: every k-th
        int step = Math.Max(1, asked.Count / Math.Max(1, Math.Min(most, asked.Count)));
        var lines = asked.Where((_, i) => i % step == 0).Take(most).ToList();
        var probe = new AiServerProbe();
        var chat = probe.Chat(server, model, null, CancellationToken.None, effort);
        var games = new Dictionary<string, (string Game, string Language)>(StringComparer.Ordinal);
        var counts = new SortedDictionary<string, int>(StringComparer.Ordinal);
        void Count(string k) => counts[k] = counts.GetValueOrDefault(k) + 1;
        var clock = System.Diagnostics.Stopwatch.StartNew();
        foreach (var p in lines)
        {
            if (!games.TryGetValue(p[0], out var g))
            {
                var doc = JsonDocument.Parse(File.ReadAllText(books[p[0]])).RootElement;
                g = games[p[0]] = (doc.GetProperty("game").GetString()!, doc.GetProperty("book").Deserialize<SourcePhrases>()!.Language);
            }
            string text = p[2].Replace("\\n", "\n");
            var answer = LineTranslation.AskModel(text, LineHandler.JobOf(new PassContext(g.Game, g.Language, p[1])), (m, t, x, s) => chat(m, t, x, s));
            string verdict = answer.Outcome != LineOutcome.Translated ? answer.Outcome.ToString() : answer.Repaired ? "repaired by the socle" : answer.Requests > 1 ? "accepted after a correction" : "accepted at once";
            Count(verdict);
            if (verdict != "accepted at once") Console.WriteLine($"  {verdict,-28} {p[0]} → {p[1]}: {text.Replace("\n", "⏎")}  ⇒  {(answer.Said ?? "").Replace("\n", "⏎")}");
            if (answer.Outcome == LineOutcome.Translated && answer.Text is { } shown)
                accepted.Add((text, shown, g.Language, p[1], $"{p[0]} → {p[1]}: {text.Replace("\n", "⏎")}  ⇒  {shown.Replace("\n", "⏎")}"));
        }
        Console.WriteLine($"RUNTIME-EVAL {model} (effort {effort}) on {lines.Count} held-out lines, {clock.Elapsed.TotalMinutes:F0} min: " + string.Join(", ", counts.Select(k => $"{k.Key} {k.Value}")));
        if (judge is null) return 0;
        // a name given back as it is needs no judge; every other accepted translation is read against its source
        int faithful = 0, read = 0;
        foreach (var a in accepted)
        {
            if (string.Equals(a.Text, a.Translation, StringComparison.Ordinal)) { faithful++; continue; }
            read++;
            if (Faithful(probe, server, judge, a.Text, a.Translation, a.Source, a.Target)) faithful++;
            else Console.WriteLine($"  judged not faithful          {a.Line}");
        }
        Console.WriteLine($"RUNTIME-JUDGE {model} judged by {judge}: {faithful}/{accepted.Count} accepted translations faithful ({read} read, the rest given back unchanged)");
        return 0;
    }

    /// <summary>
    /// --training-runtime &lt;server&gt; &lt;model&gt; &lt;out dir&gt; &lt;targets, comma-separated&gt; &lt;targets per line&gt; [phrasebooks at most]: the lines of each phrasebook, and the same lines dressed
    /// with the markers games use, translated by a teacher through the mod's own path (<see cref="LineTranslation.AskModel"/>: its instructions, its checks of the placeholders, its
    /// corrections). A line is kept only when the socle accepted the answer; the example is the FIRST request (what the model must get right at once) and the accepted answer.
    /// Appends to `train|eval/runtime.jsonl`; a line already written (by its phrasebook, text and target) is not asked again.
    /// </summary>
    public static int Runtime(string[] args)
    {
        string server = args[1], model = args[2], outDir = args[3];
        var targets = args[4].Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        int perLine = int.Parse(args[5], System.Globalization.CultureInfo.InvariantCulture);
        int most = args.Length > 6 ? int.Parse(args[6], System.Globalization.CultureInfo.InvariantCulture) : int.MaxValue;
        // theme, then variant, then language (`zh-03-1` is language zh, theme 3, variant 1): a run stopped early still holds every language in the same measure
        var books = Directory.GetFiles(Path.Combine(outDir, "phrasebooks"), "*.json")
            .Select(f => (Path: f, Parts: Path.GetFileNameWithoutExtension(f).Split('-')))
            .OrderBy(b => b.Parts[^2], StringComparer.Ordinal).ThenBy(b => b.Parts[^1], StringComparer.Ordinal).ThenBy(b => b.Path, StringComparer.Ordinal)
            .Select(b => b.Path).Take(most).ToList();
        int maxVariant = books.Max(f => int.Parse(Path.GetFileNameWithoutExtension(f)[^1..], System.Globalization.CultureInfo.InvariantCulture));
        Directory.CreateDirectory(Path.Combine(outDir, "train"));
        Directory.CreateDirectory(Path.Combine(outDir, "eval"));
        string donePath = Path.Combine(outDir, "runtime-done.tsv");
        var done = File.Exists(donePath) ? File.ReadAllLines(donePath).ToHashSet(StringComparer.Ordinal) : new HashSet<string>(StringComparer.Ordinal);
        var options = new JsonSerializerOptions { Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping };
        var probe = new AiServerProbe();
        var counts = new Dictionary<string, int>();
        void Count(string k) => counts[k] = counts.GetValueOrDefault(k) + 1;
        using var readable = new StreamWriter(Path.Combine(outDir, "runtime-read.tsv"), true, new UTF8Encoding(false)) { NewLine = "\n" };
        using var doneLog = new StreamWriter(donePath, true, new UTF8Encoding(false)) { NewLine = "\n", AutoFlush = true };

        foreach (var path in books)
        {
            string file = Path.GetFileNameWithoutExtension(path);
            // a phrasebook set aside while the run goes (--training-phrasebook-recheck) is said and passed
            if (!File.Exists(path)) { Console.WriteLine($"RUNTIME {file}: its phrasebook was set aside"); continue; }
            var doc = JsonDocument.Parse(File.ReadAllText(path)).RootElement;
            string game = doc.GetProperty("game").GetString()!;
            var book = doc.GetProperty("book").Deserialize<SourcePhrases>()!;
            bool held = maxVariant > 0 && file.EndsWith("-" + maxVariant, StringComparison.Ordinal);
            var rnd = new Random(StableSeed("runtime|" + file));
            var choices = targets.Where(t => t != book.Language).ToList();
            // written through at each line, the example and its line beside it: a run stopped anywhere leaves the two files aligned (a stopped run once left them 210 and 201 lines)
            using var output = new StreamWriter(Path.Combine(outDir, held ? "eval" : "train", "runtime.jsonl"), true, new UTF8Encoding(false)) { NewLine = "\n", AutoFlush = true };
            using var meta = new StreamWriter(Path.Combine(outDir, held ? "eval" : "train", "runtime.meta.tsv"), true, new UTF8Encoding(false)) { NewLine = "\n", AutoFlush = true };
            foreach (var text in RuntimeLines(book, rnd))
                foreach (var target in Enumerable.Range(0, perLine).Select(_ => choices[rnd.Next(choices.Count)]).Distinct())
                {
                    string key = file + "\t" + target + "\t" + text.Replace("\n", "\\n");
                    if (done.Contains(key)) { Count("already"); continue; }
                    var job = LineHandler.JobOf(new PassContext(game, book.Language, target));
                    IReadOnlyList<ChatMessage>? first = null;
                    var chat = probe.Chat(server, model, null, CancellationToken.None, "none");
                    ChatSend send = (messages, temperature, maxTokens, seed) => { first ??= messages.ToList(); return chat(messages, temperature, maxTokens, seed); };
                    var answer = LineTranslation.AskModel(text, job, send);
                    string verdict = answer.Outcome == LineOutcome.Translated && !answer.Repaired && answer.Said is { Length: > 0 } && first is { Count: 2 } ? "kept" : answer.Repaired ? "repaired by the socle" : answer.Outcome.ToString();
                    // the socle checks the markers, not the language: an answer in another language than the target (English for Portuguese, met in the sample) is asked of the teacher
                    // once more as a yes/no, and left out when it is not the target's. A name given back as it is needs no such question.
                    if (verdict == "kept" && !string.Equals(answer.Text, text, StringComparison.Ordinal) && !Faithful(probe, server, model, text, answer.Text ?? "", book.Language, target)) verdict = "judged not faithful";
                    Count(verdict + (answer.Requests > 1 && verdict == "kept" ? " after a correction" : ""));
                    readable.WriteLine(string.Join("\t", file, target, verdict, answer.Requests.ToString(System.Globalization.CultureInfo.InvariantCulture), text.Replace("\n", "⏎"), (answer.Said ?? "").Replace("\n", "⏎")));
                    if (verdict == "kept")
                    {
                        var line = new { messages = new[] { new { role = "system", content = first![0].Content }, new { role = "user", content = first[1].Content }, new { role = "assistant", content = answer.Said! } } };
                        output.WriteLine(JsonSerializer.Serialize(line, options));
                        // beside it, line for line, what the language check needs (CheckLanguage)
                        meta.WriteLine(file + "\t" + target + "\t" + (answer.Text ?? "").Replace("\n", "\\n").Replace("\t", " "));
                    }
                    if (answer.Outcome != LineOutcome.NoAnswer) { doneLog.WriteLine(key); done.Add(key); }
                }
            output.Flush();
            readable.Flush();
            doneLog.Flush();
            Console.WriteLine($"RUNTIME {file}: " + string.Join(", ", counts.OrderBy(k => k.Key, StringComparer.Ordinal).Select(k => $"{k.Key} {k.Value}")));
        }
        return 0;
    }

    /// <summary>
    /// --training-runtime-language &lt;server&gt; &lt;decision model&gt; &lt;out dir&gt;: every runtime example asked of a DECISION model « is this text written in &lt;target&gt;? » (its trade: language
    /// detection), in a pass of its own so the server loads it once. The teacher's own judge let an English answer pass for Portuguese. Writes `runtime.checked.jsonl` beside each
    /// `runtime.jsonl` with the examples the decision model is at least 0.5 sure of, and says the others.
    /// </summary>
    public static int CheckLanguage(string[] args)
    {
        string server = args[1], decider = args[2], outDir = args[3];
        // a second opinion on what the decision model leaves out: it told Traditional from Simplified Chinese badly (209 right lines out of 345 left out, p ≈ 0.4); a general model
        // asked the language alone, in a pass of its own (one change of model), keeps the right ones
        string? second = args.Length > 4 ? args[4] : null;
        var probe = new AiServerProbe();
        var parts = new List<(string Part, string[] Lines, string[][] Metas, bool[] Keep)>();
        foreach (var part in new[] { "train", "eval" })
        {
            string data = Path.Combine(outDir, part, "runtime.jsonl"), metaPath = Path.Combine(outDir, part, "runtime.meta.tsv");
            if (!File.Exists(data)) continue;
            var lines = File.ReadAllLines(data);
            var metas = File.ReadAllLines(metaPath).Select(l => l.Split('\t')).ToArray();
            if (lines.Length != metas.Length) throw new InvalidOperationException($"{part}: {lines.Length} examples and {metas.Length} lines beside them");
            parts.Add((part, lines, metas, new bool[lines.Length]));
        }
        var doubt = new List<(int Part, int Line)>();
        for (int k = 0; k < parts.Count; k++)
            for (int i = 0; i < parts[k].Lines.Length; i++)
            {
                var m = parts[k].Metas[i];
                // a phrasebook set aside since (--training-phrasebook-recheck) takes its examples with it
                if (!File.Exists(Path.Combine(outDir, "phrasebooks", m[0] + ".json"))) { Console.WriteLine($"LANGUAGE {parts[k].Part} {m[0]}: its phrasebook was set aside"); continue; }
                var question = new JsonObject { ["type"] = "noul", ["instructions"] = $"Is this text written in {m[1]}? Markers, tags, numbers and proper names do not count." };
                var reply = probe.AskDecisionAsync(server, decider, m[2].Replace("\\n", "\n"), question).GetAwaiter().GetResult();
                double p = reply.Answer is { } a && a.TryGetProperty("noul", out var n) && n.ValueKind == JsonValueKind.Number ? n.GetDouble() : -1;
                if (p >= 0.5) parts[k].Keep[i] = true;
                else { doubt.Add((k, i)); Console.WriteLine($"LANGUAGE {parts[k].Part} {m[0]} {m[1]} p={p:0.00}: {m[2]}"); }
            }
        if (second is not null)
            foreach (var (k, i) in doubt)
            {
                var m = parts[k].Metas[i];
                var reply = probe.AskStructuredAsync(server, second, "You tell the language a line of a video game is written in. Markers, tags, numbers and proper names do not count.",
                    $"Text:\n{m[2].Replace("\\n", "\n")}\n\nIs this text written in {m[1]}? Answer yes or no.", ShapingQuestion.YesNoSchema, "none").GetAwaiter().GetResult();
                bool yes = reply.Reply is { } said && said.Contains("yes", StringComparison.OrdinalIgnoreCase);
                parts[k].Keep[i] = yes;
                Console.WriteLine($"SECOND  {parts[k].Part} {m[0]} {m[1]} {(yes ? "kept" : "left out")}: {m[2]}");
            }
        foreach (var (part, lines, _, keep) in parts)
        {
            using var kept = new StreamWriter(Path.Combine(outDir, part, "runtime.checked.jsonl"), false, new UTF8Encoding(false)) { NewLine = "\n" };
            for (int i = 0; i < lines.Length; i++) if (keep[i]) kept.WriteLine(lines[i]);
            Console.WriteLine($"LANGUAGE {part}: kept {keep.Count(x => x)}, left out {keep.Count(x => !x)}");
        }
        return 0;
    }

    /// <summary>
    /// Whether a translation is written in its target language and says all its source says, asked of the teacher as a yes/no. The socle checks the markers only: the sample held an
    /// answer in English for Portuguese, and a Hindi one that kept the bold word and lost the sentence around it. The teacher judges itself: it catches the gross faults, not all.
    /// </summary>
    private static bool Faithful(AiServerProbe probe, string server, string model, string source, string translation, string sourceLanguage, string target)
    {
        var reply = probe.AskStructuredAsync(server, model,
            "You check translations of lines of a video game. Markers, tags, numbers and proper names may stay as they are. A translation is right when it is written in the target language, says everything the source says, adds nothing, and reads naturally.",
            $"Source ({sourceLanguage}):\n{source}\n\nTranslation ({target}):\n{translation}\n\nIs this translation right? Answer yes or no.", ShapingQuestion.YesNoSchema, "none").GetAwaiter().GetResult();
        return reply.Reply is { } said && said.Contains("yes", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// The lines of a phrasebook a runtime model is trained on: the ones that already hold markers, a sample of the others, and the same texts dressed with the markers games
    /// use — format slots, named slots, colour and style tags, line breaks, padding. Invented texts only; the markers are the games' conventions, never a game's own line.
    /// </summary>
    private static IEnumerable<string> RuntimeLines(SourcePhrases b, Random rnd)
    {
        var lines = new List<string> { b.SlotLine, b.TagLine, b.BreakLine, b.Letter, b.SentenceCut };
        lines.AddRange(b.Holes);
        lines.AddRange(b.Broken);
        lines.AddRange(b.Sentences.Take(3));
        lines.Add(b.Names[rnd.Next(b.Names.Length)]);
        lines.Add(b.Menu[rnd.Next(b.Menu.Length)]);
        lines.Add(b.Items[rnd.Next(b.Items.Length)]);
        string S() => b.Sentences[rnd.Next(b.Sentences.Length)];
        string Sh() => b.Short[rnd.Next(b.Short.Length)];
        string N() => b.Names[rnd.Next(b.Names.Length)];
        // the same texts as games store them around their markers
        lines.Add($"{S()} %s");
        lines.Add($"%d × {N()}");
        lines.Add($"{{playerName}}: {Sh()}");
        lines.Add($"<color=#FFD24A>{N()}</color> — {S()}");
        lines.Add($"<b>{N()}</b>\n{S()}");
        lines.Add($"<size=120%>{Sh()}</size>");
        lines.Add($"{S()}\n\n{Sh()}");
        lines.Add($"  {b.Menu[rnd.Next(b.Menu.Length)]}  ");
        lines.Add($"{{0}}/{{1}} {N()}");
        lines.Add($"<i>{Sh()}</i> {{0}}");
        lines.Add($"[{N()}] {S()}");
        return lines.Distinct(StringComparer.Ordinal);
    }

    // ─── measuring a model on the held-out phrasebooks ───────────────────────────────────────────────

    /// <summary>
    /// --training-eval &lt;out dir&gt; &lt;server&gt; &lt;general model&gt; &lt;effort: none | recommended&gt; [decision model | -] [phrasebooks at most]: the reading cases written from the
    /// phrasebooks held out of training (the last variant), asked through the pass's own door (<see cref="SmartActionRunner"/>) and judged by the cases' own judges. Says, per step,
    /// right / costs time / loses text, and which model answered. A trained model is measured on texts it never saw, in the shapes it was trained on: an honest « no regression »,
    /// never a proof it holds a real game (that is the real-game corpus).
    /// </summary>
    public static int Evaluate(string[] args)
    {
        string outDir = args[1], server = args[2], model = args[3], effort = args[4];
        string? decider = args.Length > 5 && args[5] != "-" ? args[5] : null;
        int most = args.Length > 6 ? int.Parse(args[6], System.Globalization.CultureInfo.InvariantCulture) : int.MaxValue;
        var all = Parsed(outDir);
        int maxVariant = all.Max(p => int.Parse(p.File[^1..], System.Globalization.CultureInfo.InvariantCulture));
        var testTexts = TestTexts();
        var targets = all.Select(p => p.Book.Language).Distinct().ToList();
        var cases = new List<SmartActionCase>();
        for (int i = 0; i < all.Count && cases.Count >= 0; i++)
        {
            if (!all[i].File.EndsWith("-" + maxVariant, StringComparison.Ordinal)) continue;
            if (cases.Select(c => c.Context.SourceLanguage).Distinct().Count() >= most && !cases.Any(c => c.Context.SourceLanguage == all[i].Book.Language)) continue;
            cases.AddRange(CasesOf(all, i, testTexts, targets).Where(c => c.Schema.Length > 0));
        }
        var choice = new UnityGameTranslator.Manager.Core.Model.SmartChoice(new UnityGameTranslator.Manager.Core.Model.SmartKindChoice { Model = model, Effort = effort },
            UnityGameTranslator.Manager.Core.Model.SmartChoiceSource.AllActions, decider);
        var smartServer = new UnityGameTranslator.Manager.Core.Model.SmartServer(server, null, UnityGameTranslator.Manager.Core.Model.SmartServerSource.Own);
        var probe = new AiServerProbe();
        var results = SmartActionRunner.RunAsync(ctx => new PassModel(probe, smartServer,
                kind => choice with { Decision = UnityGameTranslator.Manager.Core.Model.SmartKinds.AsksClosed(kind) ? choice.Decision : null }, ctx), probe, cases)
            .GetAwaiter().GetResult();
        Console.WriteLine($"EVAL    {model} (effort {effort}){(decider is null ? "" : " + decision " + decider)} on {cases.Count} cases of the held-out phrasebooks");
        foreach (var g in results.SelectMany(r => r.Cases).GroupBy(c => c.Case.Step).OrderBy(g => g.Key, StringComparer.Ordinal))
            Console.WriteLine($"  {g.Key,-20} right {g.Count(c => c.Right),4}/{g.Count(),-4}  costs time {g.Count(c => c.Failure is not null && c.CostsOnly),3}  loses text {g.Count(c => c.Loses),3}  refused {g.Count(c => c.Refusal is not null),3}");
        var every = results.SelectMany(r => r.Cases).ToList();
        Console.WriteLine($"  ALL                  right {every.Count(c => c.Right)}/{every.Count}  costs time {every.Count(c => c.Failure is not null && c.CostsOnly)}  loses text {every.Count(c => c.Loses)}");
        foreach (var c in every.Where(c => !c.Right)) Console.WriteLine($"  WRONG [{c.Case.Step}] {c.Case.Context.SourceLanguage}: {c.Case.Name} — {(c.Failure ?? c.Refusal)?.Replace('\n', ' ')}");
        // the replies of the wrong cases, whole, when asked: what the model said is what tells a missing member from a wrong answer
        if (Environment.GetEnvironmentVariable("UGT_EVAL_REPLIES") is { Length: > 0 } repliesPath)
            File.WriteAllLines(repliesPath, every.Where(c => !c.Right).Select(c => JsonSerializer.Serialize(new { source = c.Case.Context.SourceLanguage, c.Case.Name, failure = c.Failure ?? c.Refusal, c.Reply, c.Case.Question })));
        return 0;
    }

    // ─── soft targets for the decision model ─────────────────────────────────────────────────────────

    /// <summary>
    /// --training-d3-soft &lt;server&gt; &lt;teacher decision model&gt; &lt;out dir&gt;: `train/d3.jsonl` again, each decision with the probabilities a larger decision model gives it
    /// (`train/d3-soft.jsonl`). A model trained on hard answers alone came out overconfident (analyse/entrainement-modeles-ugt.md: « none » at 0.98 on a place whose sample misled
    /// it); the teacher's probabilities teach it when to doubt. The answer known by construction stays the judge: where the teacher's likeliest answer is another, the target is the
    /// known answer at 0.9, the rest shared — never the teacher's mistake.
    /// </summary>
    public static int SoftTargets(string[] args)
    {
        string server = args[1], teacher = args[2], outDir = args[3];
        var probe = new AiServerProbe();
        var options = new JsonSerializerOptions { Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping };
        int agree = 0, disagree = 0, failed = 0, kept = 0;
        // a decision already asked of the same teacher keeps its probabilities: a rebuild that adds cases asks only the new ones
        string softPath = Path.Combine(outDir, "train", "d3-soft.jsonl");
        var known = new Dictionary<string, JsonNode>(StringComparer.Ordinal);
        if (File.Exists(softPath))
            foreach (var old in File.ReadLines(softPath))
            {
                var o = JsonNode.Parse(old)!.AsObject();
                if (o["probabilities"] is not { } pr) continue;
                o.Remove("probabilities");
                known[o.ToJsonString()] = pr.DeepClone();
            }
        var caseOf = File.ReadLines(Path.Combine(outDir, "train", "d3.cases.jsonl")).Select(l => JsonSerializer.Deserialize<string>(l)!).ToList();
        int index = -1, firmed = 0;
        using var output = new StreamWriter(softPath, false, new UTF8Encoding(false)) { NewLine = "\n", AutoFlush = true };
        foreach (var line in File.ReadLines(Path.Combine(outDir, "train", "d3.jsonl")))
        {
            index++;
            var node = JsonNode.Parse(line)!.AsObject();
            if (known.TryGetValue(node.ToJsonString(), out var already))
            {
                kept++;
                node["probabilities"] = Firm(node, already.DeepClone().AsObject(), caseOf[index], ref firmed);
                output.WriteLine(node.ToJsonString(options));
                continue;
            }
            var question = node["question"]!.AsObject();
            bool choice = (string?)question["type"] == "choice";
            var reply = probe.AskDecisionAsync(server, teacher, (string)node["state"]!, (JsonObject)question.DeepClone()).GetAwaiter().GetResult();
            JsonObject probabilities;
            if (choice)
            {
                string truth = (string)node["answer"]!;
                var keys = question["criteria"]!.AsObject().Select(p => p.Key).ToList();
                var p = reply.Answer is { } a && a.TryGetProperty("probabilities", out var pr) && pr.ValueKind == JsonValueKind.Object
                    ? keys.ToDictionary(k => k, k => pr.TryGetProperty(k, out var v) && v.ValueKind == JsonValueKind.Number ? v.GetDouble() : 0) : null;
                double sum = p?.Values.Sum() ?? 0;
                if (p is null || sum <= 0) { failed++; Console.WriteLine("SOFT    no answer: " + reply.Failure?.Body); }
                bool agrees = p is not null && sum > 0 && p.OrderByDescending(kv => kv.Value).First().Key == truth;
                if (agrees) { agree++; probabilities = new JsonObject(keys.Select(k => KeyValuePair.Create(k, (JsonNode?)JsonValue.Create(Math.Round(p![k] / sum, 4))))); }
                else
                {
                    if (p is not null && sum > 0) disagree++;
                    probabilities = new JsonObject(keys.Select(k => KeyValuePair.Create(k, (JsonNode?)JsonValue.Create(k == truth ? 0.9 : Math.Round(0.1 / (keys.Count - 1), 4)))));
                }
            }
            else
            {
                bool truth = (bool)node["answer"]!;
                double p = reply.Answer is { } a && a.TryGetProperty("noul", out var n) && n.ValueKind == JsonValueKind.Number ? n.GetDouble() : -1;
                if (p < 0) { failed++; Console.WriteLine("SOFT    no answer: " + reply.Failure?.Body); }
                bool agrees = p >= 0 && (p >= 0.5) == truth;
                if (agrees) agree++; else if (p >= 0) disagree++;
                probabilities = new JsonObject { ["true"] = Math.Round(agrees ? p : truth ? 0.9 : 0.1, 4) };
            }
            node["probabilities"] = Firm(node, probabilities, caseOf[index], ref firmed);
            output.WriteLine(node.ToJsonString(options));
        }
        Console.WriteLine($"SOFT    the teacher agrees {agree}, disagrees {disagree} (the known answer kept at 0.9), no answer {failed}; {kept} kept from the previous file; {firmed} firmed to 0.9 (no room for doubt)");
        return 0;
    }

    /// <summary>
    /// A decision whose place says what its texts are leaves no room for doubt: its known answer is held at 0.9 at least. Measured 2026-11-29 (analyse/entrainement-modeles-ugt.md,
    /// D3 4B v4): on the engine's English words the teacher hesitated (« none » at 0.4-0.7 on 548 of 900), and the student trained on that doubt kept them all the same — and
    /// kept more for nothing on real games. Doubt is taught where the sample may mislead, never where the place answers the question.
    /// </summary>
    private static JsonObject Firm(JsonObject node, JsonObject probabilities, string caseName, ref int firmed)
    {
        if (!(EngineWordCases.Contains(caseName) || caseName == "the animation states of a button") || node["answer"] is not JsonValue v || !v.TryGetValue(out string? truth)) return probabilities;
        double p = probabilities[truth] is JsonValue pv && pv.TryGetValue(out double d) ? d : 0;
        if (p >= 0.9) return probabilities;
        firmed++;
        var keys = probabilities.Select(kv => kv.Key).ToList();
        return new JsonObject(keys.Select(k => KeyValuePair.Create(k, (JsonNode?)JsonValue.Create(k == truth ? 0.9 : Math.Round(0.1 / (keys.Count - 1), 4)))));
    }

    // ─── the cases, as JSONL ─────────────────────────────────────────────────────────────────────────

    /// <summary>The phrasebooks kept, in the order of their files: the same list for building and for measuring.</summary>
    private static List<(string File, string Game, SourcePhrases Book)> Parsed(string outDir) =>
        Directory.GetFiles(Path.Combine(outDir, "phrasebooks"), "*.json").OrderBy(f => f, StringComparer.Ordinal)
            .Select(f => (File: Path.GetFileNameWithoutExtension(f), Doc: JsonDocument.Parse(File.ReadAllText(f)).RootElement))
            .Select(b => (b.File, b.Doc.GetProperty("game").GetString()!, b.Doc.GetProperty("book").Deserialize<SourcePhrases>()!)).ToList();

    /// <summary>The reading cases of one phrasebook: its game, another language and a third one from the phrasebooks after it, invented engine names, a target of its own.</summary>
    private static List<SmartActionCase> CasesOf(List<(string File, string Game, SourcePhrases Book)> parsed, int i, HashSet<string> testTexts, List<string> targets)
    {
        var (file, game, book) = parsed[i];
        // another language for the file to leave out and the table of languages, then a third one's terms: the next phrasebooks of other languages, in a fixed order
        var others = parsed.Skip(i + 1).Concat(parsed.Take(i)).Where(p => p.Book.Code != book.Code).ToList();
        var other = others[0].Book;
        var third = others.First(p => p.Book.Code != other.Code).Book;
        int seed = StableSeed(file);
        var texts = new CaseTexts(game, book, other, (third.Language, third.Terms), Engine(seed, testTexts));
        string target = targets.Where(t => t != book.Language).ElementAt(seed % (targets.Count - 1));
        var cases = SmartActionCases.Reading(texts, target);
        // 🔴 A GAME'S FILES CUT AS THE CHAIN CUTS THEM: kinds of containers, from none to a dozen of each, in the windows a pass cuts for the context people's servers give (Ollama's 8 192 by
        // default, 16 384 with more memory), counted at the tokens-per-byte measured on the Qwen3.5 family (0.48, a pass's own prompt-calibration). Without it a model trained on windows of two or
        // three containers, each alone, put every container of a real game alone (2026-12-01, analyse/entrainement-modeles-ugt.md)
        var files = new Random(seed ^ 0x5F1E5);
        var perKind = Enumerable.Range(0, 6).Select(_ => files.Next(0, 13)).ToArray();
        if (perKind.Sum() > 0)
            cases.AddRange(SmartActionCases.GameFiles(texts, target, perKind, PromptBudget.Observed(files.Next(2) == 0 ? 8192 : 16384, 0.48)));
        // 🔴 The engine's names are English words — ids, expression ids, enum values. In any other language they read « not this language » at a glance; only a book in
        // English makes the question hard, and English is one book in twenty. Measured 2026-11-29 (analyse/entrainement-modeles-ugt.md): every decision model, trained or
        // not, answered « all » on these places with an English source and « none » with a Russian one. So an English book asks them again with other invented names,
        // once per other language: the hard version weighs as much as the easy one of every language together. The animation states are Unity's own fixed list: asked once.
        if (book.Code == "en")
        {
            int languages = parsed.Select(p => p.Book.Code).Distinct().Count();
            for (int k = 1; k < languages; k++)
                cases.AddRange(SmartActionCases.Reading(texts with { Engine = Engine(seed + k, testTexts) }, target).Where(c => EngineWordCases.Contains(c.Name)));
        }
        return cases;
    }

    /// <summary>The routing cases made of the engine's English words (see <see cref="CasesOf"/>): its ids alone (« none »), and the short words a player reads among them
    /// (<see cref="EngineNames.Readable"/>, « some »), asked only of a game in English and as hard as the first.</summary>
    private static readonly HashSet<string> EngineWordCases = new(new[] { "code strings that are only the engine's names", "the expression ids of a portrait", "the values of an enum" }
        .Concat(EngineNames.Test.Readable.Select(r => r.Name)).Concat(EngineNames.Test.Unread.Select(r => r.Name)), StringComparer.Ordinal);

    /// <summary>
    /// A right reply written the way a server holding the schema makes the model write it: Ollama turns the schema into its grammar with the properties of every object in
    /// ordinal order (measured on 0.40.19: `holds_source_language_player_text` comes out before `members`), whatever order the schema declares. An answer taught in the declared
    /// order is then asked of the model in an order it never saw — it decided « yes » before naming the members, and left out the containers that were « no »
    /// (analyse/entrainement-modeles-ugt.md). Keys in ordinal order at every depth, the reply's values untouched.
    /// </summary>
    private static string AsServed(string reply, JsonSerializerOptions options)
    {
        static JsonNode? Sorted(JsonNode? node) => node switch
        {
            JsonObject o => new JsonObject(o.OrderBy(p => p.Key, StringComparer.Ordinal).Select(p => KeyValuePair.Create(p.Key, Sorted(p.Value)))),
            JsonArray a => new JsonArray(a.Select(Sorted).ToArray()),
            null => null,
            _ => node.DeepClone(),
        };
        return Sorted(JsonNode.Parse(reply))!.ToJsonString(options);
    }

    public static int Build(string[] args)
    {
        string outDir = args[1];
        var parsed = Parsed(outDir);
        if (parsed.Count < 3) { Console.WriteLine("BUILD   needs at least three phrasebooks (a source, another language, a third)"); return 1; }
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
            string file = parsed[i].File;
            bool held = file.EndsWith("-" + maxVariant, StringComparison.Ordinal) && maxVariant > 0;
            string part = held ? "eval" : "train";
            foreach (var c in CasesOf(parsed, i, testTexts, targets))
            {
                if (c.Judge(c.RightReply) is { } wrong) throw new InvalidOperationException($"{file} [{c.Name}]: the right reply is judged wrong: {wrong}");
                var step = PassSteps.Of(c.Step)!;
                if (c.Schema.Length == 0) { Count("free (left for the teacher)"); continue; }
                var chat = JsonSerializer.Serialize(new { messages = new[] { new { role = "system", content = c.Instruction }, new { role = "user", content = c.Question }, new { role = "assistant", content = AsServed(c.RightReply, options) } } }, options);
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
                    // the case each decision comes from, line for line: the soft targets need to know which decisions leave no room for doubt
                    W(part + "/d3.cases").WriteLine(JsonSerializer.Serialize(c.Name, options));
                    Count(part + " d3");
                }
                else Count("closed but no decision question");
            }
        }
        // the translation of a line is a step of the chain too, asked the mod's way: the runtime examples a decision model checked go into both smart files
        foreach (var part in new[] { "train", "eval" })
        {
            string runtime = Path.Combine(outDir, part, "runtime.checked.jsonl");
            if (!File.Exists(runtime)) { Count(part + " runtime examples not checked yet (none added to smart)"); continue; }
            foreach (var line in File.ReadLines(runtime))
            {
                W(part + "/smart-standalone").WriteLine(line);
                W(part + "/smart-split").WriteLine(line);
                Count(part + " runtime added to smart");
            }
        }
        foreach (var w in writers.Values) w.Dispose();
        foreach (var (k, n) in counts.OrderBy(k => k.Key, StringComparer.Ordinal)) Console.WriteLine($"BUILD   {k}: {n}");
        Console.WriteLine($"BUILD   {parsed.Count} phrasebooks, the longest chat question {longest} characters");
        return 0;
    }
}
