// textasset-compare <game folder> <witness inventory.cache.json> [--fonts]
// Ours: GameTextAssets.Read. Witness: the `textasset:` blobs of the prototype's cache, read as a stream.
using System.Text.RegularExpressions;
using Newtonsoft.Json;
using UnityGameTranslator.Common.UnityFiles;
using UnityGameTranslator.Manager.Core.Extraction;
using UnityGameTranslator.Manager.Core.Extraction.Questions;
using UnityGameTranslator.Manager.Core.GameFiles;

internal static class Program
{
    private static int Main(string[] args)
    {
        Console.OutputEncoding = System.Text.Encoding.UTF8;
        // --convert-old <old file> <tokens> <glossary> <out> <report> <map>: a file the prototype left, put in the form of the socle (no game read)
        if (args.Length > 0 && args[0] == "--convert-old") return OldFileConversion.Convert(args[1], args[2], args[3], args[4], args[5], args[6]);
        // --cases-compare <keys file> <lines before> <the prototype's .cases.txt>: files only, no game read
        if (args.Length > 0 && args[0] == "--lexicon-compare") return LexiconCompare(args[1], args[2], args[3]);
        if (args.Length > 0 && args[0] == "--lexicon-questions") return LexiconQuestions(args[1], args[2], args[3]);
        if (args.Length > 0 && args[0] == "--mixed-compare") return MixedCompare(args[1], args[2], args[3], args[4]);
        if (args.Length > 0 && args[0] == "--names-compare") return NamesCompare(args[1], args[2], args[3]);
        // --edges <chars json> <out>: for each character, whether a number touching it stands as a word of its own (the socle's edge, before and after)
        if (args.Length > 0 && args[0] == "--edges") { var cs = System.Text.Json.JsonDocument.Parse(File.ReadAllBytes(args[1])).RootElement.GetProperty("chars").EnumerateArray().Select(e => e.GetString()!).ToList(); File.WriteAllLines(args[2], cs.Select(c => c + "	" + (UnityGameTranslator.Common.WordGlue.EdgeBefore(c + "1", c.Length) ? "1" : "0") + (UnityGameTranslator.Common.WordGlue.EdgeAfter("1" + c, 1) ? "1" : "0"))); return 0; }
        // --witness-proof <our file> <the prototype's file>: what ours holds against the prototype's, line by line (files only, no game read)
        if (args.Length > 0 && args[0] == "--witness-proof") return WitnessProof(args[1], args[2]);
        if (args.Length > 0 && args[0] == "--replay-pass") return ReplayPass(args);
        if (args.Length > 6 && args[0] == "--question-variant") return QuestionVariant.Run(args);
        if (args.Length > 6 && args[0] == "--hypotheses-sample") return HypothesesSample.Run(args);
        if (args.Length > 5 && args[0] == "--decision-bench") return DecisionBench.Run(args);
        if (args.Length > 7 && args[0] == "--decision-routing-sample") return DecisionRoutingSample.Run(args);
        if (args.Length > 5 && args[0] == "--decision-yesno-sample") return DecisionYesNoSample.Run(args);
        // --routing-sample <smart folder> <server url> <model> <place>...: recorded language-detection questions asked again of a model, through the pass's door
        if (args.Length > 4 && args[0] == "--routing-sample") return RoutingSample.Run(args);
        // --smart-case <source> <target> <case name> <out json>: one test case of Smart defaults as it is sent (instruction, question, schema), to ask a server by hand and read its answer
        if (args.Length > 4 && args[0] == "--smart-case")
        {
            var c = UnityGameTranslator.Manager.Core.Api.SmartActionCases.Build(args[1], args[2]).Single(x => x.Name == args[3]);
            File.WriteAllText(args[4], System.Text.Json.JsonSerializer.Serialize(new { instruction = c.Instruction, question = c.Question, schema = c.Schema, right = c.RightReply }));
            return 0;
        }
        // the training data of UGT's own models, made of invented texts (TrainingData.cs)
        if (args.Length > 6 && args[0] == "--training-phrasebook") return TrainingData.Phrasebooks(args);
        if (args.Length > 1 && args[0] == "--training-build") return TrainingData.Build(args);
        if (args.Length > 1 && args[0] == "--training-phrasebook-recheck") return TrainingData.Recheck(args);
        if (args.Length > 3 && args[0] == "--training-d3-soft") return TrainingData.SoftTargets(args);
        if (args.Length > 4 && args[0] == "--training-eval") return TrainingData.Evaluate(args);
        if (args.Length > 5 && args[0] == "--training-runtime") return TrainingData.Runtime(args);
        if (args.Length > 4 && args[0] == "--training-runtime-eval") return TrainingData.RuntimeEvaluate(args);
        if (args.Length > 3 && args[0] == "--training-runtime-language") return TrainingData.CheckLanguage(args);
        // --training-recipe-prompt: the mod's system turn for a plain line, the two languages left as « {params.source} » and « {params.target} »: what the translations.json recipe sends
        if (args.Length > 0 && args[0] == "--training-recipe-prompt")
        {
            Console.Write(UnityGameTranslator.Common.Prompts.ForGameText("\u0001T", "\u0001S", null, null, false, UnityGameTranslator.Common.TextType.Phrase, new UnityGameTranslator.Common.Prompts.Markers())
                .Replace("\u0001T", "{params.target}").Replace("\u0001S", "{params.source}"));
            return 0;
        }
        // --smart-cases-dump <out file>: every test case of Smart defaults, for every source phrasebook and every target, written whole (step, name, instruction, question, both replies
        // and the judge's verdict on each): two dumps compared prove that a change to how the cases are built left them as they were
        if (args.Length > 1 && args[0] == "--smart-cases-dump")
        {
            var sb = new System.Text.StringBuilder();
            foreach (var src in UnityGameTranslator.Manager.Core.Api.SmartActionPhrases.Sources)
                foreach (var target in UnityGameTranslator.Manager.Core.Api.SmartActionPhrases.Targets.Select(t => t.Language).Append("Finnish"))
                    foreach (var c in UnityGameTranslator.Manager.Core.Api.SmartActionCases.Build(src.Language, target))
                        sb.Append(System.Text.Json.JsonSerializer.Serialize(new { src = src.Language, target, c.Step, c.Name, c.Instruction, c.Question, c.Schema, c.RightReply, c.WrongReply,
                            rightSays = c.Judge(c.RightReply), wrongSays = c.Judge(c.WrongReply), costs = c.OnlyCosts?.Invoke(c.WrongReply) })).Append('\n');
            File.WriteAllText(args[1], sb.ToString());
            return 0;
        }
        // --smart-case-run <source> <target> <case name> <server url> <model> [decision model]: one test case of Smart defaults run as the screen runs it (SmartActionRunner), its verdict
        if (args.Length > 5 && args[0] == "--smart-case-run")
        {
            // a case by its name, or every case of an action with « action:<id> »
            var all = UnityGameTranslator.Manager.Core.Api.SmartActionCases.Build(args[1], args[2]);
            var picked = args[3].StartsWith("action:", StringComparison.Ordinal) ? all.Where(x => x.Action == args[3][7..]).ToArray() : all.Where(x => x.Name == args[3]).ToArray();
            var server = new UnityGameTranslator.Manager.Core.Model.SmartServer(args[4], null, UnityGameTranslator.Manager.Core.Model.SmartServerSource.Own);
            var choice = new UnityGameTranslator.Manager.Core.Model.SmartChoice(new UnityGameTranslator.Manager.Core.Model.SmartKindChoice { Model = args[5] }, UnityGameTranslator.Manager.Core.Model.SmartChoiceSource.AllActions, args.Length > 6 && UnityGameTranslator.Manager.Core.Model.SmartKinds.AsksClosed("routing") ? args[6] : null);
            var probe = new UnityGameTranslator.Manager.Core.Api.AiServerProbe();
            // a decision model applies only to the kinds that ask a closed question, as the resolver says (SmartResolver.DecisionOf)
            var results = UnityGameTranslator.Manager.Core.Api.SmartActionRunner.RunAsync(ctx => new PassModel(probe, server, kind => choice with { Decision = UnityGameTranslator.Manager.Core.Model.SmartKinds.AsksClosed(kind) ? choice.Decision : null }, ctx), probe, picked).GetAwaiter().GetResult();
            foreach (var r in results) foreach (var k in r.Cases) Console.WriteLine((k.Right ? "RIGHT" : "WRONG") + "  [" + k.Case.Name + "]  reply " + (k.Reply ?? "").Replace('\n', ' ') + "  " + (k.Failure ?? k.Refusal));
            return 0;
        }
        // --smart-judge <source> <target> <case name> <reply file>: the case's own verdict on a reply a server gave
        if (args.Length > 4 && args[0] == "--smart-judge")
        {
            var c = UnityGameTranslator.Manager.Core.Api.SmartActionCases.Build(args[1], args[2]).Single(x => x.Name == args[3]);
            Console.WriteLine(c.Judge(File.ReadAllText(args[4])) ?? "right");
            return 0;
        }
        // --optimize-bench <translations file> <source> <target> [--people N]: the terms, checks and links of an optimization over a file, no model, questions counted
        if (args.Length > 3 && args[0] == "--optimize-bench") return OptimizeBench.Run(args);
        // --optimize-chain <translations file> <source> <target> [--people N]: the whole optimization and what Apply would write, no model
        if (args.Length > 3 && args[0] == "--optimize-chain") return OptimizeChain.Run(args);
        // --induction-proof <record folder> <out folder> [cold file name]: the templates' induction run on the prototype's own inputs, against what it made
        if (args.Length > 0 && args[0] == "--induction-proof") return InductionProof.Run(args[1], args[2], args.Length > 3 ? args[3] : null);
        // --not-read <game folder>: what the reading of a game says it could not read, one per line
        if (args.Length > 0 && args[0] == "--not-read") { var inv = GameInventory.Read(args[1], PlanData(args[1]), GameInventory.MemoryLeft()); foreach (var n in inv.NotRead) Console.WriteLine("NOTREAD " + n); Console.WriteLine($"SOURCES {inv.Sources.Count}, NOT READ {inv.NotRead.Count}"); return 0; }
        // --grep-text <game folder> <needle>: the texts of the game's units that hold the needle (what a rule saw), one per line
        if (args.Length > 2 && args[0] == "--grep-text") { var gi = GameInventory.Read(args[1], PlanData(args[1]), GameInventory.MemoryLeft()); foreach (var t in GameUnits.Of(gi).SelectMany(u => u.Texts).Distinct().Where(t => t.Contains(args[2], StringComparison.Ordinal))) Console.WriteLine("TEXT " + t.Replace("\n", "\\n")); return 0; }
        // --listed-tokens <game folder>: each literal a type keeps in a list it replaces one by one, with the texts that hold it and whether the prototype's rule (a space outside it) and ours (also a letter of a script with no space) take it
        if (args.Length > 1 && args[0] == "--listed-tokens") { ListedTokens(args[1]); return 0; }
        if (args.Length > 0 && args[0] == "--delimiters") return Delimiters(args[1], args.Length > 2 ? args[2] : null);
        if (args.Length > 0 && args[0] == "--cases-compare") return CasesCompare(args[1], args[2], args[3]);
        string game = args[0], witness = args[1];
        string data = Directory.GetDirectories(game, "*_Data").First(d => File.Exists(Path.Combine(d, "globalgamemanagers")) || File.Exists(Path.Combine(d, "data.unity3d")));
        // --unanswered-texts <unanswered file> <out file>: the texts of the units whose routing question a replay could not answer
        if (args.Contains("--unanswered-texts")) return UnansweredTexts.Run(game, data, args[Array.IndexOf(args, "--unanswered-texts") + 1], args[Array.IndexOf(args, "--unanswered-texts") + 2]);
        if (args.Contains("--where-texts")) return WhereTexts.Run(game, data, args[Array.IndexOf(args, "--where-texts") + 1], args[Array.IndexOf(args, "--where-texts") + 2]);
        if (args.Contains("--fonts")) return Fonts(data);
        if (args.Contains("--scripts")) return Scripts(data);
        if (args.Contains("--externals")) return Externals(data);
        if (args.Contains("--classes")) return Classes(data, witness);
        if (args.Contains("--fields")) return FieldsBench(data, witness);
        if (args.Contains("--cold-replay")) return ColdReplay(game, args);
        if (args.Contains("--cold-asked")) return ColdAsked(game, args);
        if (args.Contains("--glossary-compare")) return GlossaryCompare(args[Array.IndexOf(args, "--glossary-compare") + 1], args[Array.IndexOf(args, "--glossary-compare") + 2], args[Array.IndexOf(args, "--glossary-compare") + 3], args[Array.IndexOf(args, "--glossary-compare") + 4]);
        if (args.Contains("--lines-compare")) return LinesCompare(args[Array.IndexOf(args, "--lines-compare") + 1], args[Array.IndexOf(args, "--lines-compare") + 2], args[Array.IndexOf(args, "--lines-compare") + 3], args[Array.IndexOf(args, "--lines-compare") + 4]);
        if (args.Contains("--source-left-compare")) return SourceLeftCompare(args[Array.IndexOf(args, "--source-left-compare") + 1], args[Array.IndexOf(args, "--source-left-compare") + 2], args[Array.IndexOf(args, "--source-left-compare") + 3]);
        if (args.Contains("--derived-verify")) return DerivedVerify(args[Array.IndexOf(args, "--derived-verify") + 1], args[Array.IndexOf(args, "--derived-verify") + 2]);
        if (args.Contains("--derived-compare")) return DerivedCompare(args[Array.IndexOf(args, "--derived-compare") + 1], args[Array.IndexOf(args, "--derived-compare") + 2]);
        if (args.Contains("--families-roundtrip")) return FamiliesRoundTrip(args[Array.IndexOf(args, "--families-roundtrip") + 1]);
        if (args.Contains("--extract-all")) return ExtractAll(game, data, args[Array.IndexOf(args, "--extract-all") + 1]);
        if (args.Contains("--census")) return Census(data);
        if (args.Contains("--memory")) return Memory(game, data, long.Parse(args[Array.IndexOf(args, "--memory") + 1]));
        if (args.Contains("--live")) return Live(data);
        if (args.Contains("--code-peak")) return CodePeak(game, data, args[Array.IndexOf(args, "--code-peak") + 1]);
        if (args.Contains("--tree")) return Tree(data, witness);
        if (args.Contains("--bundles")) return Bundles(data);
        if (args.Contains("--inventory")) return InventoryBench(game, data, witness, args);
        if (args.Contains("--assets")) return AssetsBench(data, witness);
        if (args.Contains("--order")) return OrderBench(data, witness);
        if (args.Contains("--recipes-ours")) return RecipesOurs(game, data, args[Array.IndexOf(args, "--recipes-ours") + 1], args[Array.IndexOf(args, "--recipes-ours") + 2]);
        if (args.Contains("--tokens-ours")) return TokensOurs(game, data, args[Array.IndexOf(args, "--tokens-ours") + 1]);
        if (args.Contains("--facts-ours")) return FactsOurs(game, data, args[Array.IndexOf(args, "--facts-ours") + 1]);
        if (args.Contains("--replay")) return Replay(game, data, args[Array.IndexOf(args, "--replay") + 1], args);
        if (args.Contains("--dump-object")) return DumpObject(data, args[Array.IndexOf(args, "--dump-object") + 1], long.Parse(args[Array.IndexOf(args, "--dump-object") + 2]));
        if (args.Contains("--units-ours")) return UnitsOurs(game, data, args[Array.IndexOf(args, "--units-ours") + 1]);

        var sw = System.Diagnostics.Stopwatch.StartNew();
        var ours = GameTextAssets.Read(data);
        Console.WriteLine($"OURS    {ours.Describe()}  [{sw.Elapsed.TotalSeconds:F1}s, {ours.Walk.FilesSeen} files, {ours.Walk.NotUnityData} not Unity data, {ours.Walk.SerializedFilesRead} serialized read]");
        Console.WriteLine($"        kinds: text {ours.Count(TextAssetKind.Text)}, base64 {ours.Count(TextAssetKind.Base64)}, binary {ours.Count(TextAssetKind.Binary)}, empty {ours.Count(TextAssetKind.Empty)}, no-text {ours.Count(TextAssetKind.NoText)}");
        foreach (var r in ours.NotRead) Console.WriteLine("        REFUSED " + r);
        { var pr = System.Diagnostics.Process.GetCurrentProcess(); Console.WriteLine($"MEMORY  peak working set after our read {pr.PeakWorkingSet64 / 1048576} MB; text held {ours.Objects.Sum(x => (long)(x.Text?.Length ?? 0)) / 1048576} M chars"); }
        if (args.Contains("--ours-only")) return 0;

        // the witness, streamed
        var blobs = new List<(string Id, string Text)>();
        string deciphered = null;
        using (var file = File.OpenText(witness))
        using (var json = new JsonTextReader(file))
        {
            while (json.Read())
            {
                if (json.TokenType == JsonToken.PropertyName && json.Depth == 1 && (string)json.Value == "Sources") ReadSources(json, blobs);
                else if (json.TokenType == JsonToken.PropertyName && json.Depth == 1 && (string)json.Value == "Deciphered") { json.Read(); deciphered = json.Value as string; }
            }
        }
        Console.WriteLine($"WITNESS {blobs.Count} textasset blobs; \"{deciphered}\"");

        static string Strip(string id) => Regex.Replace(id, @"#\d+$", "");
        var theirs = new Dictionary<(string, string), int>();
        foreach (var (id, text) in blobs) { var k = (Strip(id), text); theirs[k] = theirs.GetValueOrDefault(k) + 1; }
        var mine = new Dictionary<(string, string), int>();
        foreach (var o in ours.Objects.Where(o => o.Kind == TextAssetKind.Text)) { var k = ("textasset:" + o.File + "/" + o.Name, o.Text); mine[k] = mine.GetValueOrDefault(k) + 1; }
        var unreadIds = new Dictionary<string, int>();
        foreach (var o in ours.Objects.Where(o => o.Kind is TextAssetKind.Base64 or TextAssetKind.Binary)) { var id = "textasset:" + o.File + "/" + o.Name; unreadIds[id] = unreadIds.GetValueOrDefault(id) + 1; }

        int matched = 0, explained = 0, onlyTheirs = 0, onlyOurs = 0;
        var lines = new List<string>();
        foreach (var (k, n) in theirs)
        {
            int have = mine.GetValueOrDefault(k);
            matched += Math.Min(n, have);
            for (int i = have; i < n; i++)
            {
                if (unreadIds.TryGetValue(k.Item1, out int left) && left > 0) { unreadIds[k.Item1] = left - 1; explained++; }
                else { onlyTheirs++; lines.Add($"ONLY WITNESS {k.Item1}  ({k.Item2.Length} chars) {Show(k.Item2)}"); }
            }
        }
        foreach (var (k, n) in mine)
        {
            int have = theirs.GetValueOrDefault(k);
            for (int i = have; i < n; i++) { onlyOurs++; lines.Add($"ONLY OURS    {k.Item1}  ({k.Item2.Length} chars) {Show(k.Item2)}"); }
        }
        Console.WriteLine($"COMPARE matched {matched}; witness blobs standing for one of our not-text-as-stored (kept as written, decoded or deciphered) {explained}; ONLY WITNESS {onlyTheirs}; ONLY OURS {onlyOurs}");
        var m = Regex.Match(deciphered ?? "", @"not text as stored: (\d+)");
        int theirsN = m.Success ? int.Parse(m.Groups[1].Value) : -1;
        Console.WriteLine($"N       witness {theirsN}  ours {ours.NotTextAsStored}  {(theirsN < 0 ? "n/a (a cache from before the deciphering count)" : theirsN == ours.NotTextAsStored ? "EQUAL" : "DIFFERENT")}");
        foreach (var x in ours.Objects.Where(x => x.Kind is TextAssetKind.NoText or TextAssetKind.Empty)) Console.WriteLine($"  DROPPED BY BOTH? {x.Kind} {x.Where} #{x.PathId} \"{x.Name}\" {x.Length} bytes {(x.Text == null ? "" : Show(x.Text))}");
        // the same id on both sides with another text: where they first differ
        var wOnly = new List<((string, string) K, int N)>(); var oOnly = new List<((string, string) K, int N)>();
        foreach (var (k, n) in theirs) if (n > mine.GetValueOrDefault(k)) wOnly.Add((k, n));
        foreach (var (k, n) in mine) if (n > theirs.GetValueOrDefault(k)) oOnly.Add((k, n));
        foreach (var w in wOnly)
        {
            var twin = oOnly.FirstOrDefault(x => x.K.Item1 == w.K.Item1);
            if (twin.K.Item1 == null) continue;
            string a = w.K.Item2, b = twin.K.Item2; int d = 0;
            while (d < a.Length && d < b.Length && a[d] == b[d]) d++;
            string Ctx(string t) => JsonConvert.ToString(t.Substring(Math.Max(0, d - 12), Math.Min(40, t.Length - Math.Max(0, d - 12))));
            Console.WriteLine($"  DIFF {w.K.Item1}: witness {a.Length} chars, ours {b.Length}; first difference at {d}: witness {Ctx(a)} / ours {Ctx(b)}");
        }
        foreach (var l in lines.Take(40)) Console.WriteLine("  " + l);
        return onlyTheirs == 0 && onlyOurs == 0 && (theirsN < 0 || theirsN == ours.NotTextAsStored) ? 0 : 1;
    }

    private static string Show(string s) => JsonConvert.ToString(s.Length > 60 ? s.Substring(0, 60) + "…" : s);

    private static void ReadSources(JsonTextReader json, List<(string, string)> blobs)
    {
        json.Read(); // StartArray
        while (json.Read() && json.TokenType == JsonToken.StartObject)
        {
            string id = null, kind = null, text = null;
            while (json.Read() && json.TokenType == JsonToken.PropertyName)
            {
                string name = (string)json.Value;
                if (name == "Values") { json.Read(); json.Skip(); continue; }
                json.Read();
                if (name == "Id") id = (string)json.Value;
                else if (name == "Kind") kind = (string)json.Value;
                else if (name == "Text") text = json.Value as string;
                else json.Skip();
            }
            if (kind == "blob" && id != null && id.StartsWith("textasset:", StringComparison.Ordinal)) blobs.Add((id, text));
        }
    }

    // --fonts: the same walk as GameFonts, class 128 — files, order, versions.
    private static int Fonts(string data)
    {
        int total = 0;
        var theirs = GameFonts.FromDataFolder(data, null, withData: false, progress: (done, of) => total = of);
        var visited = new List<string>(); var newer = new HashSet<string>();
        var walk = DataFolderWalk.Run(data, FontLayouts.FontClassId, null, o =>
        {
            visited.Add($"{o.Where}#{o.Info.PathId}");
            if (o.Serialized.KeptTreeOf(o.Info) == null) { FontLayouts.For(o.VersionKey, out bool n); if (n) newer.Add(UnityVersions.Text(o.VersionKey)); }
        });
        var theirFonts = theirs.Fonts.Select(f => $"{f.Where}#{f.PathId}").ToList();
        bool sameFiles = walk.FilesSeen == total;
        bool sameOrder = theirFonts.SequenceEqual(visited);
        bool sameNewer = theirs.NewerThanTable.SetEquals(newer);
        var theirRefused = theirs.NotRead.Select(p => p.Key).Distinct().OrderBy(x => x).ToList();
        var ourRefused = walk.NotRead.Where(r => !r.Reason.StartsWith("an older web bundle")).Select(r => r.File).Distinct().OrderBy(x => x).ToList();
        bool sameRefused = theirRefused.SequenceEqual(ourRefused);
        Console.WriteLine($"FONTS   files {walk.FilesSeen} vs {total} {(sameFiles ? "SAME" : "DIFFERENT")}; fonts {visited.Count} vs {theirFonts.Count}, order {(sameOrder ? "SAME" : "DIFFERENT")}; newer-than-table {(sameNewer ? "SAME" : "DIFFERENT")} ({string.Join(",", newer)}); refused files {(sameRefused ? "SAME" : "DIFFERENT")} ({theirRefused.Count} vs {ourRefused.Count}); web bundles named by us only: {walk.NotRead.Count(r => r.Reason.StartsWith("an older web bundle"))}");
        return sameFiles && sameOrder && sameNewer && sameRefused ? 0 : 1;
    }

    // --scripts: where the MonoBehaviours of a game find their MonoScript — this file (FileID 0) or another (needs the externals table).
    private static int Scripts(string data)
    {
        long same = 0, other = 0; var files = new Dictionary<int, long>(); long monoScripts = 0;
        var walk = DataFolderWalk.Run(data, 114, null, o =>
        {
            var stream = o.Stream; stream.Position = 16; bool big = stream.ReadByte() == 1;
            var r = new UnityFileReader(stream, big);
            r.Position = o.Info.Start + 12 + 4;   // m_GameObject PPtr (12) then m_Enabled (1, aligned to 4)
            int fileId = r.I32();
            if (fileId == 0) same++; else { other++; files[fileId] = files.GetValueOrDefault(fileId) + 1; }
        });
        var scripts = DataFolderWalk.Run(data, 115, null, o => monoScripts++);
        Console.WriteLine($"SCRIPTS MonoBehaviours {walk.ObjectsVisited}: script in the same file {same}, in another {other} (file ids {string.Join(",", files.OrderByDescending(f => f.Value).Take(6).Select(f => f.Key + "x" + f.Value))}); MonoScript objects {monoScripts}; refused {walk.NotRead.Count}");
        return 0;
    }

    // --externals: the externals table of every serialized file holding a MonoBehaviour: does it read, and what does file id 1 name?
    private static int Externals(string data)
    {
        var seen = new HashSet<string>(); var firsts = new Dictionary<string, int>(); int files = 0, failed = 0;
        var walk = DataFolderWalk.Run(data, 114, null, o =>
        {
            if (!seen.Add(o.Where)) return;
            files++;
            try { var e = o.Serialized.Externals; var first = e.Count > 0 ? e[0].PathName : "(none)"; firsts[first] = firsts.GetValueOrDefault(first) + 1; }
            catch (UnityFileFormatException ex) { failed++; Console.WriteLine("  EXTERNALS FAILED " + o.Where + ": " + ex.Message); }
        });
        Console.WriteLine($"EXTERNALS files with MonoBehaviours {files}, failed {failed}; first external: {string.Join(" ; ", firsts.OrderByDescending(f => f.Value).Take(6).Select(f => f.Value + "x " + f.Key))}");
        return failed == 0 ? 0 : 1;
    }

    // --classes: the class of every MonoBehaviour, against the classes the witness holds fields of (`field:<class>:<path>` sources).
    private static int Classes(string data, string witness)
    {
        var sw = System.Diagnostics.Stopwatch.StartNew();
        var ours = MonoBehaviourScripts.Read(data);
        var pr = System.Diagnostics.Process.GetCurrentProcess();
        var byClass = ours.Objects.Where(o => o.Script != null).GroupBy(o => o.Script.FullName).ToDictionary(g => g.Key, g => g.Count());
        Console.WriteLine($"OURS    {ours.Objects.Count} MonoBehaviours, {byClass.Count} classes, {ours.Unplaced.Count()} without a class, {ours.NotRead.Count()} refusals, {ours.Scripts.Count} scripts [{sw.Elapsed.TotalSeconds:F1}s, peak {pr.PeakWorkingSet64 / 1048576} MB]");
        foreach (var g in ours.Unplaced.GroupBy(u => u.Why).OrderByDescending(g => g.Count()).Take(5)) Console.WriteLine($"        UNPLACED {g.Count()}x {g.Key}");
        foreach (var r in ours.NotRead.Take(5)) Console.WriteLine("        REFUSED " + r);
        var theirs = new HashSet<string>();
        var byObject = new Dictionary<(string File, long PathId), string>();
        using (var file = File.OpenText(witness))
        using (var json = new JsonTextReader(file))
        {
            while (json.Read())
            {
                if (json.TokenType != JsonToken.PropertyName || json.Depth != 1 || (string)json.Value != "Sources") continue;
                json.Read();
                while (json.Read() && json.TokenType == JsonToken.StartObject)
                {
                    string id = null, cls = null;
                    while (json.Read() && json.TokenType == JsonToken.PropertyName)
                    {
                        string name = (string)json.Value;
                        if (name == "Values")
                        {
                            json.Read();
                            if (cls == null) { json.Skip(); continue; }
                            // [ { "Path": "file/asset/pathId:field", "Value": ..., "Asset": n }, ... ]
                            while (json.Read() && json.TokenType == JsonToken.StartObject)
                            {
                                string path = null;
                                while (json.Read() && json.TokenType == JsonToken.PropertyName)
                                {
                                    string vn = (string)json.Value;
                                    json.Read();
                                    if (vn == "Path") path = (string)json.Value; else json.Skip();
                                }
                                if (path == null) continue;
                                int colon = path.IndexOf(':');
                                string left = colon < 0 ? path : path.Substring(0, colon);
                                int slash = left.LastIndexOf('/');
                                if (slash < 0 || !long.TryParse(left.Substring(slash + 1), out long pid)) continue;
                                int first = left.IndexOf('/');
                                // the file is the part before the asset name; it may itself hold slashes: try each cut
                                byObject[(left.Substring(0, slash), pid)] = cls;
                            }
                            continue;
                        }
                        json.Read();
                        if (name == "Id")
                        {
                            id = (string)json.Value;
                            if (id.StartsWith("field:", StringComparison.Ordinal)) { int c = id.IndexOf(':', 6); cls = id.Substring(6, (c < 0 ? id.Length : c) - 6); theirs.Add(cls); }
                        }
                        else json.Skip();
                    }
                }
            }
        }
        // our classes by (file/asset-less key) : the witness path is file/asset/pathId, so index ours by every prefix of file + asset name
        var oursByKey = new Dictionary<(string, long), HashSet<string>>();
        foreach (var o in ours.Objects.Where(o => o.Script != null))
        {
            var key = (o.File + "/" + o.Name, o.PathId);
            if (!oursByKey.TryGetValue(key, out var set)) oursByKey[key] = set = new HashSet<string>();
            set.Add(o.Script.FullName);
        }
        int agree = 0, disagree = 0, absent = 0; var shown = 0;
        foreach (var (k, cls) in byObject)
        {
            if (!oursByKey.TryGetValue((k.File, k.PathId), out var set)) { absent++; if (shown++ < 5) Console.WriteLine($"        ABSENT {k.File} #{k.PathId} ({cls})"); }
            else if (set.Contains(cls)) agree++;
            else { disagree++; if (shown++ < 5) Console.WriteLine($"        DISAGREE {k.File} #{k.PathId}: witness {cls}, ours {string.Join("/", set)}"); }
        }
        Console.WriteLine($"OBJECTS witness objects holding texts {byObject.Count}: same class {agree}, other class {disagree}, not found in ours {absent}");
        var missing = theirs.Where(c => !byClass.ContainsKey(c)).OrderBy(c => c).ToList();
        Console.WriteLine($"WITNESS {theirs.Count} classes with texts; of them found among ours {theirs.Count - missing.Count}; MISSING {missing.Count}");
        foreach (var c in missing.Take(15)) Console.WriteLine("        MISSING " + c);
        return missing.Count == 0 && disagree == 0 && absent == 0 ? 0 : 1;
    }

    private static ulong Fnv(ulong h, string s) { foreach (char c in s) { h ^= c; h *= 1099511628211UL; } h ^= 0xFF; h *= 1099511628211UL; return h; }
    private static readonly Regex Index = new(@"\[\d+\]", RegexOptions.Compiled);

    // --fields: every string field of every MonoBehaviour, against the witness's `field:` sources — same
    // source id, same full path, same text, as multisets.
    private static int FieldsBench(string data, string witness)
    {
        var sw = System.Diagnostics.Stopwatch.StartNew();
        var ours = new Dictionary<ulong, int>();
        long ourCount = 0;
        long liveMax = 0, heapMax = 0;
        bool memoryOnly = Environment.GetCommandLineArgs().Contains("--memory-only");
        var reading = MonoBehaviourFields.Read(data, f =>
        {
            if (memoryOnly) { ourCount++; return; }
            if (f.Path == "m_Name" || !f.Value.Any(char.IsLetter)) return;
            ulong h = 14695981039346656037UL;
            h = Fnv(h, "field:" + f.Class + ":" + Index.Replace(f.Path, "[*]"));
            h = Fnv(h, f.File + "/" + f.ObjectName + "/" + f.PathId + ":" + f.Path);
            h = Fnv(h, f.Value);
            ours[h] = ours.GetValueOrDefault(h) + 1;
            ourCount++;
        }, null, (done, of) =>
        {
            if (!memoryOnly || done % 100 != 0) return;
            long live = GC.GetTotalMemory(true);
            liveMax = Math.Max(liveMax, live);
            heapMax = Math.Max(heapMax, GC.GetGCMemoryInfo().HeapSizeBytes);
        });
        var pr = System.Diagnostics.Process.GetCurrentProcess();
        Console.WriteLine($"OURS    {reading.Objects} MonoBehaviours, {reading.ObjectsRead} read, {reading.Refused.Count} refused (registries not read {reading.RegistriesNotRead}), {ourCount} texts [{sw.Elapsed.TotalSeconds:F1}s, peak {pr.PeakWorkingSet64 / 1048576} MB]; {reading.Verdict}");
        foreach (var g in reading.Refused.GroupBy(r => (r.Class, Short(r.Reason))).OrderByDescending(g => g.Count()).Take(12)) Console.WriteLine($"        REFUSED {g.Count()}x {g.Key.Class}: {g.Key.Item2}");
        foreach (var r in reading.Walk.NotRead.Concat(reading.Scripts.Walk.NotRead).Take(5)) Console.WriteLine("        WALK REFUSED " + r);

        if (memoryOnly)
        {
            long end = GC.GetTotalMemory(true);
            Console.WriteLine($"MEMORY  live managed heap: at the end {end / 1048576} MB, highest while reading (sampled every 100 files, after a forced collection) {liveMax / 1048576} MB; managed heap size at those samples up to {heapMax / 1048576} MB; process peak {pr.PeakWorkingSet64 / 1048576} MB");
            return 0;
        }
        long theirCount = 0, matched = 0;
        var onlyTheirs = new List<string>();
        using (var file = File.OpenText(witness))
        using (var json = new JsonTextReader(file))
        {
            while (json.Read())
            {
                if (json.TokenType != JsonToken.PropertyName || json.Depth != 1 || (string)json.Value != "Sources") continue;
                json.Read();
                while (json.Read() && json.TokenType == JsonToken.StartObject)
                {
                    string id = null;
                    while (json.Read() && json.TokenType == JsonToken.PropertyName)
                    {
                        string name = (string)json.Value;
                        if (name == "Values")
                        {
                            json.Read();
                            if (id == null || !id.StartsWith("field:", StringComparison.Ordinal)) { json.Skip(); continue; }
                            while (json.Read() && json.TokenType == JsonToken.StartObject)
                            {
                                string path = null, value = null;
                                while (json.Read() && json.TokenType == JsonToken.PropertyName)
                                {
                                    string vn = (string)json.Value; json.Read();
                                    if (vn == "Path") path = (string)json.Value; else if (vn == "Value") value = (string)json.Value; else json.Skip();
                                }
                                theirCount++;
                                ulong h = 14695981039346656037UL;
                                h = Fnv(h, id); h = Fnv(h, path); h = Fnv(h, value);
                                if (ours.TryGetValue(h, out int n) && n > 0) { ours[h] = n - 1; matched++; }
                                else if (onlyTheirs.Count < 8) onlyTheirs.Add($"{id}  {path}  {JsonConvert.ToString(value.Length > 50 ? value.Substring(0, 50) + "…" : value)}");
                            }
                            continue;
                        }
                        json.Read();
                        if (name == "Id") id = (string)json.Value; else json.Skip();
                    }
                }
            }
        }
        long onlyOurs = ours.Values.Sum();
        Console.WriteLine($"COMPARE witness {theirCount} texts; matched {matched}; ONLY WITNESS {theirCount - matched}; ONLY OURS {onlyOurs}");
        foreach (var l in onlyTheirs) Console.WriteLine("        ONLY WITNESS " + l);
        // what only we read: a second reading names it (the first kept hashes only)
        if (onlyOurs > 0 && onlyOurs <= 100000)
        {
            var left = ours.Where(p => p.Value > 0).ToDictionary(p => p.Key, p => p.Value);
            int shown = 0;
            MonoBehaviourFields.Read(data, f =>
            {
                if (shown >= 12 || f.Path == "m_Name" || !f.Value.Any(char.IsLetter)) return;
                ulong h = 14695981039346656037UL;
                h = Fnv(h, "field:" + f.Class + ":" + Index.Replace(f.Path, "[*]"));
                h = Fnv(h, f.File + "/" + f.ObjectName + "/" + f.PathId + ":" + f.Path);
                h = Fnv(h, f.Value);
                if (left.TryGetValue(h, out int n) && n > 0) { left[h] = n - 1; shown++; Console.WriteLine($"        ONLY OURS field:{f.Class}:{Index.Replace(f.Path, "[*]")}  {f.File}/{f.ObjectName}/{f.PathId}:{f.Path}  {JsonConvert.ToString(f.Value.Length > 50 ? f.Value.Substring(0, 50) + "…" : f.Value)}"); }
            });
        }
        return theirCount == matched && onlyOurs == 0 ? 0 : 1;
    }

    private static string Short(string reason) => Regex.Replace(reason.Length > 150 ? reason.Substring(0, 150) : reason, @"\d{3,}", "N");

    // --live: where the live heap sits — the walk alone, the script index, the reading.
    // --tree: the scenes' tree (Transform -> GameObject, father) against the witness's `Parents`.
    private static int Tree(string data, string witness)
    {
        var sw = System.Diagnostics.Stopwatch.StartNew();
        var reading = SceneTree.Read(data);
        var pr = System.Diagnostics.Process.GetCurrentProcess();
        Console.WriteLine($"OURS    {reading.Describe()} [{sw.Elapsed.TotalSeconds:F1}s, peak {pr.PeakWorkingSet64 / 1048576} MB]; fathers elsewhere {reading.FathersElsewhere}, fathers missing {reading.FathersMissing}");
        foreach (var r in reading.NotRead.Take(8)) Console.WriteLine("        REFUSED " + r);

        // The prototype keeps ONE entry per file: in a bundle with several serialized files, the last one that has links.
        var ours = new Dictionary<string, SceneTreeFile>(StringComparer.Ordinal);
        var perFile = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var f in reading.Files) { ours[f.File] = f; perFile[f.File] = perFile.GetValueOrDefault(f.File) + 1; }

        Dictionary<string, Dictionary<long, long>>? theirs = null;
        using (var file = File.OpenText(witness))
        using (var json = new JsonTextReader(file))
        {
            while (json.Read())
            {
                if (json.TokenType != JsonToken.PropertyName || json.Depth != 1 || (string)json.Value != "Parents") continue;
                json.Read();
                theirs = new JsonSerializer().Deserialize<Dictionary<string, Dictionary<long, long>>>(json);
                break;
            }
        }
        if (theirs is null) { Console.WriteLine("WITNESS has no Parents"); return 2; }

        long same = 0, onlyOurs = 0, onlyTheirs = 0, different = 0, theirTotal = theirs.Sum(p => (long)p.Value.Count);
        int multi = 0;
        foreach (var (file, tp) in theirs)
        {
            if (!ours.TryGetValue(file, out var o)) { onlyTheirs += tp.Count; Console.WriteLine($"        WITNESS-ONLY file {file} ({tp.Count})"); continue; }
            if (perFile[file] > 1) multi++;
            foreach (var (k, v) in tp)
            {
                if (!o.Parents.TryGetValue(k, out var ov)) onlyTheirs++;
                else if (ov != v) { different++; if (different <= 5) Console.WriteLine($"        DIFF {file} object {k}: ours {ov}, witness {v}"); }
                else same++;
            }
            foreach (var k in o.Parents.Keys) if (!tp.ContainsKey(k)) onlyOurs++;
        }
        foreach (var (file, o) in ours) if (!theirs.ContainsKey(file)) { onlyOurs += o.Parents.Count; Console.WriteLine($"        OURS-ONLY file {file} ({o.Parents.Count})"); }
        Console.WriteLine($"WITNESS {theirTotal} links in {theirs.Count} files; SAME {same}, DIFFERENT {different}, ONLY WITNESS {onlyTheirs}, ONLY OURS {onlyOurs} (bundles with several files holding links: {multi})");
        return different + onlyTheirs + onlyOurs == 0 ? 0 : 1;
    }

    // --bundles: bundles holding more than one serialized file, and the texts we read in all but the LAST file
    // of each (the prototype's per-file entries keep the last one only, in the places it keys by file).
    private static int Bundles(string data)
    {
        var innerOrder = new Dictionary<string, List<string>>(StringComparer.Ordinal);   // file -> inner entries met, in order
        var texts = new Dictionary<(string, string), long>();
        void Met(string file, string? inner, long n)
        {
            if (inner is null) return;
            if (!innerOrder.TryGetValue(file, out var l)) innerOrder[file] = l = new List<string>();
            if (!l.Contains(inner)) l.Add(inner);
            texts[(file, inner)] = texts.GetValueOrDefault((file, inner)) + n;
        }
        var assets = GameTextAssets.Read(data);
        foreach (var o in assets.Objects) if (o.Kind == TextAssetKind.Text) Met(o.File, o.Inner, 1);
        int mono = 0;
        if (Directory.Exists(Path.Combine(data, "Managed")))
        {
            MonoBehaviourFields.Read(data, f => Met(f.File, f.Inner, 1));
            mono = 1;
        }
        var tree = SceneTree.Read(data);
        foreach (var f in tree.Files) Met(f.File, f.Inner, 0);
        // Every serialized file of a bundle counts, even with no text: the walk's total names them.
        var multi = innerOrder.Where(p => p.Value.Count > 1).ToList();
        long skipped = 0, total = texts.Values.Sum();
        foreach (var (file, list) in multi) foreach (var inner in list.Take(list.Count - 1)) skipped += texts.GetValueOrDefault((file, inner));
        Console.WriteLine($"BUNDLES with more than one serialized file holding texts or tree links: {multi.Count}; texts in them {multi.Sum(p => p.Value.Sum(i => texts.GetValueOrDefault((p.Key, i))))}, in all but the last file of each {skipped}; all texts counted {total} (TextAssets text + {(mono == 1 ? "Mono fields" : "no Mono fields")}); serialized files read {assets.Walk.SerializedFilesRead}");
        return 0;
    }

    // --inventory: the families of the inventory's sources that Manager.Core now reads, against the witness's `Sources`:
    // `code:` (the code's literals and their consumers), `file:` / `zip:` (files beside the game), and the TextAssets'
    // blobs (`textasset:`), whichever of them the witness holds. Each family is compared as a multiset of
    // (source id, path, value) or (source id, text).
    private static int InventoryBench(string game, string data, string witness, string[] args)
    {
        var sw = System.Diagnostics.Stopwatch.StartNew();
        var ours = new Dictionary<ulong, int>();
        var families = new Dictionary<string, (long Ours, long Theirs, long Matched)>();
        void Add(string family, ulong h) { ours[h] = ours.GetValueOrDefault(h) + 1; var f = families.GetValueOrDefault(family); families[family] = (f.Ours + 1, f.Theirs, f.Matched); }
        static ulong Hash(string id, string path, string value) { ulong h = 14695981039346656037UL; h = Fnv(h, id); h = Fnv(h, path); return Fnv(h, value); }

        // the reader of the game's code, as the product chooses it (the IL as Mono's, the native code as IL2CPP's)
        var reader = CodeReaders.For(game, data);
        CodeLiteralsReading codeForKeys = null;
        if (reader is not null)
        {
            var swCode = System.Diagnostics.Stopwatch.StartNew();
            var code = codeForKeys = reader.Literals();
            Console.WriteLine($"OURS    code literals read in {swCode.Elapsed.TotalSeconds:F1}s");
            // --by-text: a witness written by an older prototype names a use by its method and IL position, not by the
            // heap offset: the two are compared as sets of (source, text)
            bool byText = args.Contains("--by-text");
            var seenOurs = new HashSet<ulong>();
            foreach (var l in code.Literals)
            {
                ulong h = Hash(l.Consumer.Length == 0 ? $"code:{l.Dll}" : $"code:{l.Dll}|{l.Consumer}", byText ? "" : l.Offset.ToString(), l.Text);
                if (!byText || seenOurs.Add(h)) Add("code", h);
            }
            Console.WriteLine($"OURS    code: {code.Literals.Count} uses of literals with a letter ({code.Every.Count} distinct literals), calls a decryptor: {code.CallsDecryptor}; {code.Verdict}");
            foreach (var n in code.NotRead) Console.WriteLine("        NOT READ " + n);
        }
        static string StripN(string id) => Regex.Replace(id, @"#\d+$", "");
        var assets = GameTextAssets.Read(data);
        foreach (var o in assets.Objects.Where(o => o.Kind == TextAssetKind.Text)) Add("textasset-blob", Hash(o.SourceId, "", o.Text));
        var unreadAssets = assets.Objects.Where(o => o.Kind is TextAssetKind.Base64 or TextAssetKind.Binary)
            .Select(o => new UnreadAsset(o.SourceId, o.Bytes, o.Kind == TextAssetKind.Base64)).ToList();
        var swDec = System.Diagnostics.Stopwatch.StartNew();
        var deciphering = TextDeciphering.Run(unreadAssets, codeForKeys?.Every ?? new List<string>(), codeForKeys?.CallsDecryptor ?? false);
        Console.WriteLine($"OURS    deciphering took {swDec.Elapsed.TotalSeconds:F1}s ({codeForKeys?.Every.Count} literals as key candidates, {unreadAssets.Count} assets)");
        foreach (var t in deciphering.Texts) Add("textasset-blob", Hash(t.Id, "", t.Text));
        Console.WriteLine($"OURS    deciphering: {deciphering.Describe()}");
        var swLoose = System.Diagnostics.Stopwatch.StartNew();
        var loose = GameLooseFiles.Read(Path.Combine(data, "StreamingAssets"), GameInventory.MemoryLeft());
        Console.WriteLine($"OURS    loose files read in {swLoose.Elapsed.TotalSeconds:F1}s");
        foreach (var t in loose.Texts) Add(t.Id.StartsWith("zip:", StringComparison.Ordinal) ? "zip-blob" : "file-blob", Hash(t.Id, "", t.Text));
        Console.WriteLine($"OURS    loose files: {loose.FilesSeen} seen, {loose.UnityFiles} Unity, {loose.NotText} not text, {loose.ZipEntriesNotText} zip entries not text, {loose.Texts.Count} texts; {loose.Verdict}");
        foreach (var n in loose.NotRead.Take(10)) Console.WriteLine("        NOT READ " + n);
        Console.WriteLine($"OURS    read in {sw.Elapsed.TotalSeconds:F1}s, peak {System.Diagnostics.Process.GetCurrentProcess().PeakWorkingSet64 / 1048576} MB");

        var onlyTheirs = new List<string>();
        var seenTheirs = new HashSet<ulong>();
        var theirUnread = new List<string>();
        var wanted = new[] { "code:", "file:", "zip:", "textasset:" };
        using (var file = File.OpenText(witness))
        using (var json = new JsonTextReader(file))
        {
            while (json.Read())
            {
                if (json.TokenType == JsonToken.PropertyName && json.Depth == 1 && (string)json.Value == "Unread")
                {
                    json.Read();
                    if (json.TokenType == JsonToken.StartArray) while (json.Read() && json.TokenType == JsonToken.String) theirUnread.Add((string)json.Value);
                    continue;
                }
                if (json.TokenType == JsonToken.PropertyName && json.Depth == 1 && (string)json.Value == "Deciphered") { json.Read(); Console.WriteLine("WITNESS deciphering: " + json.Value); continue; }
                if (json.TokenType != JsonToken.PropertyName || json.Depth != 1 || (string)json.Value != "Sources") continue;
                json.Read();
                while (json.Read() && json.TokenType == JsonToken.StartObject)
                {
                    string id = null, kind = null;
                    while (json.Read() && json.TokenType == JsonToken.PropertyName)
                    {
                        string name = (string)json.Value;
                        if (name == "Values")
                        {
                            json.Read();
                            string family = id == null ? null : wanted.FirstOrDefault(w => id.StartsWith(w, StringComparison.Ordinal))?.TrimEnd(':');
                            if (family == null || json.TokenType != JsonToken.StartArray) { json.Skip(); continue; }
                            while (json.Read() && json.TokenType == JsonToken.StartObject)
                            {
                                string path = null, value = null;
                                while (json.Read() && json.TokenType == JsonToken.PropertyName)
                                {
                                    string vn = (string)json.Value; json.Read();
                                    if (vn == "Path") path = (string)json.Value; else if (vn == "Value") value = (string)json.Value; else json.Skip();
                                }
                                bool textOnly = family == "code" && args.Contains("--by-text");
                                ulong wh = Hash(id, textOnly ? "" : path, value);
                                if (textOnly && !seenTheirs.Add(wh)) continue;
                                Them(family, wh, $"{id}  {path}  {JsonConvert.ToString(value.Length > 50 ? value.Substring(0, 50) + "…" : value)}");
                            }
                            continue;
                        }
                        json.Read();
                        if (name == "Id") id = (string)json.Value;
                        else if (name == "Kind") kind = (string)json.Value;
                        else if (name == "Text" && id != null && json.Value is string text && wanted.Any(w => id.StartsWith(w, StringComparison.Ordinal)))
                            Them(wanted.First(w => id.StartsWith(w, StringComparison.Ordinal)).TrimEnd(':') + "-blob", Hash(StripN(id), "", text), $"{id}  (blob) {JsonConvert.ToString(text.Length > 50 ? text.Substring(0, 50) + "…" : text)}");
                        else json.Skip();
                    }
                }
            }
        }
        void Them(string family, ulong h, string shown)
        {
            var f = families.GetValueOrDefault(family);
            if (ours.TryGetValue(h, out int n) && n > 0) { ours[h] = n - 1; families[family] = (f.Ours, f.Theirs + 1, f.Matched + 1); }
            else { families[family] = (f.Ours, f.Theirs + 1, f.Matched); if (onlyTheirs.Count < 12) onlyTheirs.Add(shown); }
        }
        bool exact = true;
        foreach (var (family, f) in families.OrderBy(p => p.Key))
        {
            Console.WriteLine($"COMPARE {family}: witness {f.Theirs}; ours {f.Ours}; matched {f.Matched}; ONLY WITNESS {f.Theirs - f.Matched}; ONLY OURS {f.Ours - f.Matched}");
            if (f.Theirs != f.Matched || f.Ours != f.Matched) exact = false;
        }
        foreach (var l in onlyTheirs) Console.WriteLine("        ONLY WITNESS " + l);
        var mineUnread = deciphering.Unread.OrderBy(x => x, StringComparer.Ordinal).ToList();
        var theirsUnread = theirUnread.OrderBy(x => x, StringComparer.Ordinal).ToList();
        bool sameUnread = mineUnread.SequenceEqual(theirsUnread.Select(StripN).OrderBy(x => x, StringComparer.Ordinal).ToList());
        Console.WriteLine($"COMPARE unread: witness {theirUnread.Count}; ours {deciphering.Unread.Count}; {(sameUnread ? "SAME" : "DIFFERENT")}");
        return exact && sameUnread ? 0 : 1;
    }

    // --assets: the primitives of the MonoBehaviours that hold text, against the witness's `Assets` (one dictionary per
    // asset). The witness was written on a machine whose culture writes a decimal comma: our numbers are written the
    // same way here to compare, and invariant everywhere else.
    private static int AssetsBench(string data, string witness)
    {
        var sw = System.Diagnostics.Stopwatch.StartNew();
        var ours = new Dictionary<ulong, int>();
        long ourCount = 0, ourValues = 0;
        static ulong HashAsset(IEnumerable<KeyValuePair<string, string>> values)
        {
            ulong h = 14695981039346656037UL;
            foreach (var (k, v) in values) { h = Fnv(h, k); h = Fnv(h, v ?? "\u0001null"); }
            return h;
        }
        var reading = MonoBehaviourFields.Read(data, _ => { }, null, null, a =>
        {
            ourCount++; ourValues += a.Values.Count;
            ulong h = HashAsset(a.Values);
            ours[h] = ours.GetValueOrDefault(h) + 1;
        }, System.Globalization.CultureInfo.GetCultureInfo("fr-FR"));
        Console.WriteLine($"OURS    {ourCount} assets, {ourValues} primitives [{sw.Elapsed.TotalSeconds:F1}s, peak {System.Diagnostics.Process.GetCurrentProcess().PeakWorkingSet64 / 1048576} MB]");

        long theirCount = 0, matched = 0, theirValues = 0;
        var shown = new List<string>();
        var shownWhole = new List<List<KeyValuePair<string, string>>>();
        using (var file = File.OpenText(witness))
        using (var json = new JsonTextReader(file))
        {
            while (json.Read())
            {
                if (json.TokenType != JsonToken.PropertyName || json.Depth != 1 || (string)json.Value != "Assets") continue;
                json.Read();
                while (json.Read() && json.TokenType == JsonToken.StartObject)
                {
                    var values = new List<KeyValuePair<string, string>>();
                    while (json.Read() && json.TokenType == JsonToken.PropertyName)
                    {
                        string k = (string)json.Value; json.Read();
                        values.Add(new KeyValuePair<string, string>(k, json.Value as string));
                    }
                    theirCount++; theirValues += values.Count;
                    ulong h = HashAsset(values);
                    if (ours.TryGetValue(h, out int n) && n > 0) { ours[h] = n - 1; matched++; }
                    else if (shown.Count < 5) { shown.Add(string.Join(" | ", values.Take(6).Select(v => v.Key + "=" + v.Value))); shownWhole.Add(values); }
                }
                break;
            }
        }
        long onlyOurs = ours.Values.Sum();
        Console.WriteLine($"COMPARE assets: witness {theirCount} ({theirValues} primitives); matched {matched}; ONLY WITNESS {theirCount - matched}; ONLY OURS {onlyOurs}");
        foreach (var l in shown) Console.WriteLine("        ONLY WITNESS " + l);
        // what only we read, set against what only they hold: the keys that differ (a second reading keeps the unmatched ones whole)
        if (onlyOurs > 0 && onlyOurs <= 1000)
        {
            var left = ours.Where(p => p.Value > 0).ToDictionary(p => p.Key, p => p.Value);
            var oursWhole = new List<List<KeyValuePair<string, string>>>();
            MonoBehaviourFields.Read(data, _ => { }, null, null, a =>
            {
                ulong h = HashAsset(a.Values);
                if (oursWhole.Count < 5 && left.TryGetValue(h, out int n) && n > 0) { left[h] = n - 1; oursWhole.Add(a.Values.ToList()); }
            }, System.Globalization.CultureInfo.GetCultureInfo("fr-FR"));
            foreach (var mine in oursWhole)
            {
                var theirs = shownWhole.FirstOrDefault(t => t.Count > 3 && mine.Count > 3 && t[1].Value == mine[1].Value && t[2].Value == mine[2].Value);
                if (theirs is null) { Console.WriteLine("        ONLY OURS " + string.Join(" | ", mine.Take(6).Select(v => v.Key + "=" + v.Value))); continue; }
                var other = theirs.ToDictionary(v => v.Key, v => v.Value);
                var wrong = mine.Where(v => !other.TryGetValue(v.Key, out var o) || o != v.Value).Take(6).Select(v => $"{v.Key}: ours {v.Value} / theirs {(other.TryGetValue(v.Key, out var t) ? t : "(absent)")}");
                var missing = theirs.Where(v => mine.All(m => m.Key != v.Key)).Take(6).Select(v => $"{v.Key}: only theirs {v.Value}");
                Console.WriteLine($"        DIFFERS {mine.Count} keys ours, {theirs.Count} theirs: " + string.Join(" | ", wrong.Concat(missing)));
            }
        }
        return theirCount == matched && onlyOurs == 0 ? 0 : 1;
    }

    // The order the prototype met the files in: Directory.EnumerateFiles(data, "*", AllDirectories), which on Windows lists
    // a directory's files by name without case, then goes into its subdirectories, a directory after the one before it
    // (a queue). Rebuilt here from names alone so that it holds on any system.
    private static List<string> FileOrder(string root)
    {
        var order = new List<string>();
        var queue = new Queue<string>();
        queue.Enqueue(root);
        while (queue.Count > 0)
        {
            var dir = queue.Dequeue();
            var files = Directory.GetFiles(dir).Select(f => Path.GetFileName(f)).ToList();
            files.Sort(StringComparer.OrdinalIgnoreCase);
            foreach (var f in files) order.Add(Path.GetRelativePath(root, Path.Combine(dir, f)).Replace('\\', '/'));
            var dirs = Directory.GetDirectories(dir).Select(d => Path.GetFileName(d)).ToList();
            dirs.Sort(StringComparer.OrdinalIgnoreCase);
            foreach (var d in dirs) queue.Enqueue(Path.Combine(dir, d));
        }
        return order;
    }

    // --order: do the field sources come in the order the witness has them (sources, and the values of each)?
    private static int OrderBench(string data, string witness)
    {
        var rank = FileOrder(data).Select((f, i) => (f, i)).ToDictionary(p => p.f, p => p.i, StringComparer.Ordinal);
        var rows = new List<(int Rank, int Seq, string Id, string Path)>();
        int seq = 0;
        static string Gen(string path) => Regex.Replace(path, @"\[\d+\]", "[*]");
        MonoBehaviourFields.Read(data, f =>
        {
            if (f.Path == "m_Name" || !f.Value.Any(char.IsLetter)) return;
            rows.Add((rank.GetValueOrDefault(f.File, int.MaxValue), seq++, "field:" + f.Class + ":" + Gen(f.Path), $"{f.File}/{f.ObjectName}/{f.PathId}:{f.Path}"));
        });
        var bySource = new Dictionary<string, List<string>>(StringComparer.Ordinal);
        var ourIds = new List<string>();
        foreach (var r in rows.OrderBy(r => r.Rank).ThenBy(r => r.Seq))
        {
            if (!bySource.TryGetValue(r.Id, out var l)) { bySource[r.Id] = l = new List<string>(); ourIds.Add(r.Id); }
            l.Add(r.Path);
        }
        var theirIds = new List<string>();
        var theirPaths = new Dictionary<string, List<string>>(StringComparer.Ordinal);
        using (var file = File.OpenText(witness))
        using (var json = new JsonTextReader(file))
        {
            while (json.Read())
            {
                if (json.TokenType != JsonToken.PropertyName || json.Depth != 1 || (string)json.Value != "Sources") continue;
                json.Read();
                while (json.Read() && json.TokenType == JsonToken.StartObject)
                {
                    string id = null;
                    while (json.Read() && json.TokenType == JsonToken.PropertyName)
                    {
                        string name = (string)json.Value;
                        if (name == "Values")
                        {
                            json.Read();
                            if (id == null || !id.StartsWith("field:", StringComparison.Ordinal) || json.TokenType != JsonToken.StartArray) { json.Skip(); continue; }
                            var l = new List<string>();
                            while (json.Read() && json.TokenType == JsonToken.StartObject)
                            {
                                string path = null;
                                while (json.Read() && json.TokenType == JsonToken.PropertyName) { string vn = (string)json.Value; json.Read(); if (vn == "Path") path = (string)json.Value; else json.Skip(); }
                                l.Add(path);
                            }
                            theirIds.Add(id); theirPaths[id] = l;
                            continue;
                        }
                        json.Read();
                        if (name == "Id") id = (string)json.Value; else json.Skip();
                    }
                }
                break;
            }
        }
        bool sameIds = ourIds.SequenceEqual(theirIds);
        int sameValues = 0, differ = 0;
        foreach (var id in theirIds)
        {
            if (bySource.TryGetValue(id, out var mine) && mine.SequenceEqual(theirPaths[id])) sameValues++;
            else { differ++; if (differ <= 3) Console.WriteLine($"        VALUES DIFFER in {id}: ours {bySource.GetValueOrDefault(id)?.Count} first {bySource.GetValueOrDefault(id)?.FirstOrDefault()}; witness {theirPaths[id].Count} first {theirPaths[id].FirstOrDefault()}"); }
        }
        Console.WriteLine($"ORDER   field sources: ours {ourIds.Count}, witness {theirIds.Count}, same sequence of sources: {sameIds}; values in the same order in {sameValues} of {theirIds.Count} sources");
        if (!sameIds) { int i = 0; while (i < Math.Min(ourIds.Count, theirIds.Count) && ourIds[i] == theirIds[i]) i++; Console.WriteLine($"        first difference at {i}: ours {(i < ourIds.Count ? ourIds[i] : "-")} | witness {(i < theirIds.Count ? theirIds[i] : "-")}"); }
        return sameIds && differ == 0 ? 0 : 1;
    }

    // --units-ours <folder>: the sources and the units of our inventory, in the form units-witness writes (same hashes),
    // to be put side by side with the prototype's own.
    private static int UnitsOurs(string game, string data, string folder)
    {
        var sw = System.Diagnostics.Stopwatch.StartNew();
        Directory.CreateDirectory(folder);
        var inv = GameInventory.Read(game, data, GameInventory.MemoryLeft());
        Console.WriteLine($"OURS    inventory read in {sw.Elapsed.TotalSeconds:F1}s: {inv.Sources.Count} sources, {inv.Assets.Count} assets; {inv.Verdict}, {inv.NotRead.Count} named");
        foreach (var n in inv.NotRead.Take(6)) Console.WriteLine("        NOT READ " + n);
        static ulong H(ulong h, string s) { foreach (char c in s ?? "\u0001null") { h ^= c; h *= 1099511628211UL; } h ^= 0xFF; h *= 1099511628211UL; return h; }
        const ulong Seed = 14695981039346656037UL;
        using (var w = new StreamWriter(Path.Combine(folder, "sources-ours.tsv"), false, new System.Text.UTF8Encoding(false)))
            foreach (var s in inv.Sources)
            {
                ulong h = Seed, p = Seed, a = Seed;
                if (!s.IsBlob) foreach (var v in s.Values) { h = H(h, v.Value); p = H(p, v.Path); a = H(a, v.Asset.ToString()); }
                else h = H(h, s.Text);
                w.WriteLine($"{s.Id}\t{(s.IsBlob ? "blob" : "values")}\t{(s.IsBlob ? s.Text.Length : s.Values.Count)}\t{h:x16}\t{p:x16}\t{a:x16}\t{s.Owner}");
            }
        var units = GameUnits.Of(inv);
        using (var w = new StreamWriter(Path.Combine(folder, "units-ours.tsv"), false, new System.Text.UTF8Encoding(false)))
            foreach (var u in units)
            {
                ulong t = Seed, p = Seed, l = Seed, a = Seed;
                for (int i = 0; i < u.Texts.Count; i++) { t = H(t, u.Texts[i]); p = H(p, u.Path[i]); l = H(l, u.Last[i]); a = H(a, u.Asset[i].ToString()); }
                w.WriteLine($"{u.Id}\t{u.Texts.Count}\t{t:x16}\t{p:x16}\t{l:x16}\t{a:x16}");
            }
        Console.WriteLine($"OURS    {units.Count} units [{sw.Elapsed.TotalSeconds:F1}s, peak {System.Diagnostics.Process.GetCurrentProcess().PeakWorkingSet64 / 1048576} MB]");
        return 0;
    }

    // --dump-object <file> <pathId>: the bytes of one MonoBehaviour, as hex and as text (a study of a layout).
    private static int DumpObject(string data, string file, long pathId)
    {
        UnityGameTranslator.Manager.Core.GameFiles.DataFolderWalk.Run(data, 114, null, o =>
        {
            if (o.File != file || o.Info.PathId != pathId) return;
            var bytes = new byte[o.Info.Size];
            o.Stream.Position = o.Info.Start;
            o.Stream.ReadExactly(bytes);
            File.WriteAllBytes(Path.Combine(Path.GetTempPath(), "object.bin"), bytes);
            Console.WriteLine($"{bytes.Length} bytes written to object.bin");
        });
        return 0;
    }

    // --replay <the prototype's out/<jeu> folder>: the model-asking steps replayed from the answers the prototype recorded —
    // the code questions, the windows of the families question, the routing — nothing is sent anywhere.
    private static int Replay(string game, string data, string outDir, string[] args)
    {
        string Opt(string name, string def) { int i = Array.IndexOf(args, name); return i >= 0 && i + 1 < args.Length ? args[i + 1] : def; }
        string language = Opt("--language", "English"), target = Opt("--target", "French");
        int context = int.Parse(Opt("--ctx", "32768"));
        var sw = System.Diagnostics.Stopwatch.StartNew();
        var inv = GameInventory.Read(game, data, GameInventory.MemoryLeft());
        var units = GameUnits.Of(inv);
        var world = new SceneObjects(inv);
        Console.WriteLine($"GAME    {inv.Sources.Count} sources, {units.Count} units [{sw.Elapsed.TotalSeconds:F1}s]");

        // 1. the containers, and the windows of the families question
        var containers = HypothesesQuestion.Of(units);
        // --bound: the product's way (a token per byte); --ratio <r>: scaled by what a server said (tokens per byte); neither: the prototype's, which the recorded questions need
        PromptBudget budget = Opt("--ratio", null!) is string said ? PromptBudget.Observed(context, double.Parse(said, System.Globalization.CultureInfo.InvariantCulture)) : args.Contains("--bound") ? PromptBudget.Bound(context) : context;
        var windows = HypothesesQuestion.Windows(containers.Others, budget, world);
        var logFile = Path.Combine(outDir, "hypotheses-log.txt");
        var theirWindows = File.Exists(logFile)
            ? File.ReadLines(logFile).Where(l => l.StartsWith("=== window of ", StringComparison.Ordinal)).Select(l => int.Parse(Regex.Match(l, @"window of (\d+) containers").Groups[1].Value)).ToList()
            : new List<int>();
        Console.WriteLine($"C1      containers: {containers.Others.Count} asked in families + {containers.CodeByUse.Count} code assemblies asked alone; windows ours [{string.Join(", ", windows.Select(w => w.Count))}], the prototype's log [{string.Join(", ", theirWindows)}]");

        // 2. the code assemblies, each asked alone
        var codeRecord = RecordedAnswers.ReadFlags(Path.Combine(outDir, "code-holds.byquestion.json"));
        var code = ExtractionReplay.Code(containers, language, context, codeRecord, 3);
        Console.WriteLine($"C1      code questions: {code.Assemblies} assemblies, answered from the record {code.Holds.Count}, not recorded {(code.Assemblies - code.Holds.Count)} ({codeRecord.Count} recorded)");
        foreach (var m in code.Missing.Take(1)) Console.WriteLine(m.Message);

        // 3. the recorded families against our containers
        var families = RecordedFamilies.Read(Path.Combine(outDir, "hypotheses.json")).ToList();
        var added = Path.Combine(outDir, "hypotheses-added.json");
        if (File.Exists(added)) families.AddRange(RecordedFamilies.Read(added));
        var inFamilies = families.SelectMany(f => f.Members).ToHashSet(StringComparer.Ordinal);
        var ours = containers.Others.Select(c => c.Name).Concat(containers.CodeByUse.Select(c => c.Name)).ToHashSet(StringComparer.Ordinal);
        Console.WriteLine($"C1      families: {families.Count} ({families.Count(f => f.Holds != "no")} yes or unsure); containers of ours no family names: {ours.Count(n => !inFamilies.Contains(n))}; members no container of ours has: {inFamilies.Count(n => !ours.Contains(n))}");
        foreach (var f in families.Where(f => f.Members.Count == 1 && containers.CodeByUse.Any(c => c.Name == f.Members[0])))
            if (code.Holds.TryGetValue(f.Members[0], out var h) && h != (f.Holds == "yes")) Console.WriteLine($"        CODE FAMILY DIFFERS {f.Members[0]}: recorded {f.Holds}, answer {h}");

        // 4. the routing
        var toRoute = ExtractionReplay.ToRoute(units, families);
        var routeRecord = RecordedAnswers.ReadAnswers(Path.Combine(outDir, "route-three.byquestion.json"));
        var routed = ExtractionReplay.Route(toRoute, units, world, language, routeRecord, 3);
        Console.WriteLine($"C2      routing: {routed.Units} units, {routed.DistinctQuestions} distinct questions, answered {routed.Answers.Count}, not recorded {routed.Units - routed.Answers.Count - routed.TooFewAnswers}, too few answers {routed.TooFewAnswers}; the record holds {routeRecord.Count} questions, {routeRecord.WithCrLf} written with CRLF");
        foreach (var m in routed.Missing.Take(2)) Console.WriteLine(m.Message);
        foreach (var g in toRoute.Where(u => !routed.Answers.ContainsKey(u.Id)).GroupBy(u => GameUnits.Container(u.Id))) Console.WriteLine($"        NOT ANSWERED {g.Count()} units of {g.Key}");
        var asked = new HashSet<string>(toRoute.Select(u => RecordedAnswers<IReadOnlyList<string>>.WithLfLineEnds(RoutingQuestion.Of(language, RoutingQuestion.PlaceOf(u, world, RoutingQuestion.VersionsIndex(units))))), StringComparer.Ordinal);
        Console.WriteLine($"C2      recorded questions that none of ours is: {routeRecord.Questions.Count(q => !asked.Contains(q))} (older runs, parts of units cut by the selection, units no longer asked)");

        // 5. the whole of lot 3 and 4: routing, selection of the mixed units, routing of the parts, shaping, holes — against the prototype's logs
        var assets = new AssetFields(inv.Assets);
        var selections = RecordedAnswers.ReadReplies(Path.Combine(outDir, "selection-cache.json"));
        var kept = ExtractionReplay.Kept(units, families, assets, world, language, context, routeRecord, selections);
        Console.WriteLine($"C3      cuttable (mixed and with a choice): {kept.Selection.Containers} containers asked; cut by the catalogue's languages {kept.CutByCatalogue}; parts {kept.Selection.Parts.Count} ({kept.Selection.Parts.Sum(p => p.Texts.Count)} texts); not recorded {kept.Selection.Missing.Count}; did not fit {kept.Selection.DidNotFit}");
        Console.WriteLine($"C2      kept {kept.Kept.Count} units, {kept.Kept.Sum(u => u.Texts.Count)} texts; routed without an answer (more recent than the record): {kept.Unanswered.Count}");
        foreach (var m in kept.Selection.Missing.Take(1)) Console.WriteLine(m.Message);
        string LogDiff(string name, string ours)
        {
            var file = Path.Combine(outDir, name);
            if (!File.Exists(file)) return $"{name}: the prototype wrote none";
            var theirs = File.ReadAllText(file).Replace("\r\n", "\n").Split('\n');
            var mine = ours.Replace("\r\n", "\n").Split('\n');
            var theirCount = theirs.GroupBy(l => l).ToDictionary(g => g.Key, g => g.Count());
            int onlyOurs = 0;
            foreach (var l in mine) { if (theirCount.TryGetValue(l, out int n) && n > 0) theirCount[l] = n - 1; else onlyOurs++; }
            int onlyTheirs = theirCount.Values.Sum();
            int i = 0; while (i < Math.Min(theirs.Length, mine.Length) && theirs[i] == mine[i]) i++;
            string first = i < Math.Min(theirs.Length, mine.Length) ? $"; first difference at line {i + 1}: prototype `{(theirs[i].Length > 140 ? theirs[i].Substring(0, 140) : theirs[i])}` / ours `{(mine[i].Length > 140 ? mine[i].Substring(0, 140) : mine[i])}`" : "";
            return $"{name}: {theirs.Length} lines of the prototype, {mine.Length} of ours; lines only the prototype's {onlyTheirs}, only ours {onlyOurs}{first}";
        }
        Console.WriteLine("        " + LogDiff("selection-log.txt", kept.Selection.Log));

        var shaped = ExtractionReplay.Shape(kept.Kept, RecordedAnswers.ReadReplies(Path.Combine(outDir, "shaping-cache.json")));
        Console.WriteLine($"C4      shaping: {shaped.Asked} units asked, {shaped.Hidden} with hidden parts, {shaped.Accepted} with a shown form, {shaped.Retried} at the second attempt, {shaped.InventedRefused} refused for writing text the game does not store, {shaped.Decoded} texts decoded; not recorded {shaped.Missing.Count}");
        foreach (var m in shaped.Missing.Take(1)) Console.WriteLine(m.Message);
        Console.WriteLine("        " + LogDiff("shaping-log.txt", shaped.Log));

        // the game's tokens and variables, from the code — what the prototype wrote is the witness
        var codeFacts = (CodeReaders.For(game, data) ?? throw new InvalidOperationException("no reader reads this game's code")).Facts();
        var found = GameTokens.Find(codeFacts.Facts, shaped.Units);
        var tokens = found.Tokens;
        var tokensFile = Path.Combine(outDir, "tokens.json");
        var theirTokens = File.Exists(tokensFile) ? System.Text.Json.JsonSerializer.Deserialize<List<string>>(File.ReadAllText(tokensFile)) ?? new List<string>() : new List<string>();
        Console.WriteLine($"C5      tokens: ours [{string.Join(", ", found.Tokens)}], the prototype's [{string.Join(", ", theirTokens)}]; {(found.Tokens.SequenceEqual(theirTokens) ? "SAME" : "DIFFERENT")}");
        foreach (var n in found.Notes) Console.WriteLine("        " + n);
        Console.WriteLine("        " + LogDiff("tokens-replaced.txt", string.Join("\n", found.ReplacedLines) + "\n"));
        Console.WriteLine("        " + LogDiff("tokens-sources.txt", string.Join("\n", found.SourcesLines) + "\n"));
        var vars = GameVariables.Find(codeFacts.Facts, found.Tokens);
        Console.WriteLine($"C5      variables: {vars.PlayerFilledFields.Count} fields the player fills, {vars.Declared.Count} declared");
        Console.WriteLine("        " + LogDiff("variables.txt", string.Join("\n", vars.Lines) + "\n"));
        var markup = GameTokens.MarkupReplacements(codeFacts.Facts, shaped.Units, found.Tokens);
        Console.WriteLine($"C5      markup replacements: {string.Join(", ", markup.Select(m => JsonText.Quote(m.From) + "→" + JsonText.Quote(m.To)))}");
        var theirRun = Directory.GetFiles(outDir, "run-regen-20261108.log").FirstOrDefault();
        if (theirRun != null)
            foreach (var l in File.ReadLines(theirRun).Where(l => l.Contains("markup replacements of the code"))) Console.WriteLine("        prototype's run: " + l.Trim());
        var holes = ExtractionReplay.Holes(shaped.Units, tokens, RecordedAnswers.ReadReplies(Path.Combine(outDir, "holes-cache-units.json")));
        Console.WriteLine($"C6      holes: {shaped.Units.Count} units, asked from the record {holes.Asked}, numbers {holes.Found}, no digit {holes.NoDigit}, not in the texts {holes.NotInTexts}, game tokens {holes.TokenPieces}, format holes left braced {holes.FormatHoles}; not recorded {holes.Missing.Count}");
        foreach (var m in holes.Missing.Take(1)) Console.WriteLine(m.Message);
        Console.WriteLine("        " + LogDiff("holes-log.txt", holes.Log));

        // C8: the extraction written. Never under the prototype's folder (its files are the reference): into the folder given.
        if (Opt("--extract", null!) is string extractTo)
        {
            Directory.CreateDirectory(extractTo);
            var shownUnits = holes.Units;
            string UnitsJson(IEnumerable<GameUnit> list) => Newtonsoft.Json.JsonConvert.SerializeObject(list.Select(u => new { u.Id, u.Texts, u.Last, u.Path, u.Asset }).ToList());
            File.WriteAllText(Path.Combine(extractTo, "shown.json"), UnitsJson(shownUnits));
            File.WriteAllText(Path.Combine(extractTo, "kept.json"), UnitsJson(kept.Kept));
            var gameKeys = GameKeys.Of(codeFacts.Facts, tokens, markup);
            var extracted = GameExtraction.Build(shownUnits, kept.Kept, units, codeFacts.Facts, gameKeys, inv.SerializedFields());
            File.WriteAllText(Path.Combine(extractTo, "extracted-ours.json"), RecipeJson.Strings(extracted.Keys));
            File.WriteAllText(Path.Combine(extractTo, "extracted-units-ours.json"), RecipeJson.Map(extracted.Units));
            Console.WriteLine($"C8      extracted {extracted.Keys.Count} keys ({extracted.AddedByRecipes} added by the recipes, {extracted.WrittenAsFormat} format strings also keyed as written), {extracted.Units.Count} units");
            // the file a cold translation leaves, from the answers the prototype's own file holds (the final answer of each key)
            if (Opt("--cold", null!) is string coldPath)
            {
                var answers = RecordedAnswers.ReadFinalLines(coldPath);
                string uuid = System.Text.Json.JsonDocument.Parse(File.ReadAllBytes(coldPath)).RootElement.GetProperty("_uuid").GetString()!;
                var header = new ColdFileHeader(Opt("--game-name", "Game"), Opt("--steam-id", null!), language, target, uuid);
                var glossaryFile = coldPath + ".glossary.json";
                var keptGlossary = File.Exists(glossaryFile) ? System.Text.Json.JsonSerializer.Deserialize<Dictionary<string, string>>(File.ReadAllText(glossaryFile))! : new Dictionary<string, string>();
                var glossary = GameGlossary.Of(extracted.Keys, keptGlossary, TermDelimiters.Find(extracted.Keys, tokens)?.Syntax ?? TermSyntax.None);
                Console.WriteLine($"C9      glossary: {keptGlossary.Count} kept words; {glossary.Terms.Count} terms found in the texts and kept ({glossary.Terms.Count(t => t.Kind == TermKind.WordOfNames)} words of names, {glossary.Terms.Count(t => t.Kind == TermKind.BetweenDelimiters)} between delimiters); the glossary holds no word for {glossary.NotKept.Count}; {glossary.NotWritten.Count} of its words are not written by this extraction; {glossary.Terms.Count(t => answers.ContainsKey(t.Key))} of the terms' keys are lines of the extraction already ({glossary.Terms.Count(t => answers.TryGetValue(t.Key, out var own) && own != t.Word)} saying another word)");
                foreach (var id in glossary.NotKept.Take(5)) Console.WriteLine("        NOT KEPT " + id);
                foreach (var id in glossary.NotWritten.Take(5)) Console.WriteLine("        NOT WRITTEN " + id);
                var cold = ColdFile.Assemble(header, extracted.Keys, answers, glossary.Terms, extracted.Recipes.Templates, tokens, vars.Declared);
                foreach (var n in cold.Notes.Take(5)) Console.WriteLine("        NOTE " + n);
                File.WriteAllText(Path.Combine(extractTo, "cold-ours.json"), cold.Json);
                Console.WriteLine($"C9      cold file: format {cold.Format}, {cold.Lines.Count} lines, {cold.Skipped.Count} left out");
                foreach (var sk in cold.Skipped.Take(8)) Console.WriteLine("        LEFT OUT " + sk.Key.Replace("\n", "\\n") + " - " + sk.Why);
            }

            // against what the prototype last wrote (older than its last record on some games: said, not proven)
            foreach (var (name, mine) in new[] { ("extracted.json", "extracted-ours.json"), ("extracted-units.json", "extracted-units-ours.json") })
            {
                var theirs = Path.Combine(outDir, name);
                if (!File.Exists(theirs)) { Console.WriteLine($"        {name}: the prototype wrote none"); continue; }
                var a = File.ReadAllText(theirs).Replace("\r\n", "\n").Split('\n'); var b = File.ReadAllText(Path.Combine(extractTo, mine)).Replace("\r\n", "\n").Split('\n');
                int i = 0; while (i < Math.Min(a.Length, b.Length) && a[i] == b[i]) i++;
                Console.WriteLine($"        {name}: the prototype's file {a.Length} lines, ours {b.Length}; " + (i == a.Length && i == b.Length ? "IDENTICAL" : $"first difference at line {i + 1}"));
            }
        }

        // what the prototype kept after the routing (hypotheses-verified.txt)
        var verified = Path.Combine(outDir, "hypotheses-verified.txt");
        if (File.Exists(verified))
        {
            var theirKept = File.ReadLines(verified).Where(l => l.StartsWith("KEPT ", StringComparison.Ordinal)).Select(l => l.Substring(5)).ToHashSet(StringComparer.Ordinal);
            var ourKept = kept.Kept.Select(u => u.Id).ToHashSet(StringComparer.Ordinal);
            Console.WriteLine($"C2/C3   units kept: ours {ourKept.Count}, the prototype's {theirKept.Count}; only ours {ourKept.Count(i => !theirKept.Contains(i))}, only the prototype's {theirKept.Count(i => !ourKept.Contains(i))}");
            foreach (var i in theirKept.Where(i => !ourKept.Contains(i)).Take(4)) Console.WriteLine("        ONLY THE PROTOTYPE KEPT " + i);
            foreach (var i in ourKept.Where(i => !theirKept.Contains(i)).Take(4)) Console.WriteLine("        ONLY WE KEPT " + i);
        }
        Console.WriteLine($"DONE    [{sw.Elapsed.TotalSeconds:F1}s, peak {System.Diagnostics.Process.GetCurrentProcess().PeakWorkingSet64 / 1048576} MB]");
        return 0;
    }

    // --facts-ours <folder>: what our reading of the game's code established, listed as units-witness --facts lists the prototype's.
    // a literal of the code may hold a lone surrogate (an invalid UTF-16 text): written as the replacement character, the same on both sides
    private static void Lines(string path, IEnumerable<string> lines) => File.WriteAllLines(path, lines, new System.Text.UTF8Encoding(false, false));

    private static int FactsOurs(string game, string data, string folder)
    {
        var sw = System.Diagnostics.Stopwatch.StartNew();
        Directory.CreateDirectory(folder);
        // the reader of the game's code, as the product chooses it
        var reading = (CodeReaders.For(game, data) ?? throw new InvalidOperationException("no reader reads this game's code")).Facts();
        var facts = reading.Facts;
        Console.WriteLine($"OURS    code: {reading.Assemblies} assemblies, {facts.Calls.Count} calls, {facts.WrittenFrom.Count} fields written [{sw.Elapsed.TotalSeconds:F1}s, peak {System.Diagnostics.Process.GetCurrentProcess().PeakWorkingSet64 / 1048576} MB]; {reading.Verdict}");
        foreach (var n in reading.NotRead.Take(5)) Console.WriteLine("        NOT READ " + n);
        string D(string name) => Path.Combine(folder, name);
        IEnumerable<string> Table(Dictionary<string, Dictionary<string, int>> t) => t.OrderBy(p => p.Key, StringComparer.Ordinal)
            .SelectMany(p => new[] { p.Key }.Concat(p.Value.OrderByDescending(v => v.Value).Select(v => $"  {v.Value,3}\u00d7 {v.Key}")));
        Lines(D("facts-written-ours.txt"), Table(facts.WrittenFrom));
        Lines(D("facts-passed-ours.txt"), Table(facts.PassedFrom));
        Lines(D("facts-returns-ours.txt"), Table(facts.Returns));
        Lines(D("facts-replaced-ours.txt"), facts.Replaced.OrderBy(p => p.Key, StringComparer.Ordinal)
            .Select(p => $"{p.Key} computed {p.Value.Computed} literal {p.Value.Literal}").Concat(Table(facts.ReplacedFrom)));
        Lines(D("facts-calls-ours.txt"), facts.Calls.Select((c, i) => $"#{i} {c.Callee}({string.Join(" , ", c.Arguments)})  in {c.In}  from [{string.Join(",", c.From)}]"));
        Lines(D("facts-fieldcalls-ours.txt"), facts.FieldCalls.Select(f => $"{f.Field} <- #{f.Call} in {f.In}"));
        Lines(D("facts-fieldtypes-ours.txt"), facts.FieldTypes.OrderBy(p => p.Key, StringComparer.Ordinal).Select(p => $"{p.Key} = {p.Value}"));
        Lines(D("facts-methods-ours.txt"), facts.MethodNames.OrderBy(p => p.Key, StringComparer.Ordinal).Select(p => $"{p.Key} {p.Value.Count}")
            .Concat(facts.TypeAssembly.OrderBy(p => p.Key, StringComparer.Ordinal).Select(p => $"{p.Key} in {p.Value}")));
        return 0;
    }

    private static void ListedTokens(string game)
    {
        string data = PlanData(game);
        var inv = GameInventory.Read(game, data, GameInventory.MemoryLeft());
        var texts = GameUnits.Of(inv).SelectMany(u => u.Texts).Distinct().ToList();
        var facts = (CodeReaders.For(game, data) ?? throw new InvalidOperationException("no reader reads this game's code")).Facts().Facts;
        foreach (var token in GameTokens.ListedTokens(facts).Where(t => t.Any(char.IsLetter)).Distinct())
        {
            var holding = texts.Where(t => t.Contains(token, StringComparison.Ordinal)).ToList();
            var prototype = holding.Where(t => t.Replace(token, "").Trim().Contains(' ')).ToList();
            var ours = holding.Where(t => GameTokens.StandsInSentence(t, token)).ToList();
            Console.WriteLine($"LISTED {token}	{holding.Count} texts	prototype {prototype.Count}	ours {ours.Count}");
            foreach (var t in ours.Except(prototype).Take(5)) Console.WriteLine("        ONLY OURS: " + t.Replace("\n", "\\n"));
        }
    }

    // --tokens-ours <folder>: the tokens and variables of the game, from the units of our inventory taken as the shown texts, listed as units-witness --tokens lists the prototype's.
    private static int TokensOurs(string game, string data, string folder)
    {
        var sw = System.Diagnostics.Stopwatch.StartNew();
        Directory.CreateDirectory(folder);
        var inv = GameInventory.Read(game, data, GameInventory.MemoryLeft());
        var units = GameUnits.Of(inv);
        var facts = (CodeReaders.For(game, data) ?? throw new InvalidOperationException("no reader reads this game's code")).Facts().Facts;
        var found = GameTokens.Find(facts, units);
        var vars = GameVariables.Find(facts, found.Tokens);
        Lines(Path.Combine(folder, "tokens-list-ours.txt"), found.Tokens);
        Lines(Path.Combine(folder, "markup-ours.txt"), GameTokens.MarkupReplacements(facts, units, found.Tokens).Select(m => JsonText.Quote(m.From) + " -> " + JsonText.Quote(m.To)));
        Lines(Path.Combine(folder, "tokens-replaced-ours.txt"), found.ReplacedLines);
        Lines(Path.Combine(folder, "tokens-sources-ours.txt"), found.SourcesLines);
        Lines(Path.Combine(folder, "variables-ours.txt"), vars.Lines);
        Lines(Path.Combine(folder, "variables-json-ours.txt"), new[] { string.Join(";", vars.Declared.Select(v => $"{v.Id},{v.Name},{v.Class},{v.Path}")) });
        Console.WriteLine($"OURS    {found.Tokens.Count} tokens, {vars.Declared.Count} variables [{sw.Elapsed.TotalSeconds:F1}s]");
        foreach (var n in found.Notes) Console.WriteLine("        " + n);
        return 0;
    }

    // --recipes-ours <out folder> <all|noncode>: the recipes of the game, from the units of our inventory, with the same two answers units-witness --recipes stands in with.
    private static int RecipesOurs(string game, string data, string folder, string mode)
    {
        var sw = System.Diagnostics.Stopwatch.StartNew();
        Directory.CreateDirectory(folder);
        var inv = GameInventory.Read(game, data, GameInventory.MemoryLeft());
        var units = GameUnits.Of(inv);
        var kept = (mode == "noncode" ? units.Where(u => !u.Id.StartsWith("code:", StringComparison.Ordinal)) : units).SelectMany(u => u.Texts).Where(t => mode != "mixed" || t.Sum(c => (int)c) % 2 == 0).ToHashSet(StringComparer.Ordinal);
        var facts = (CodeReaders.For(game, data) ?? throw new InvalidOperationException("no reader reads this game's code")).Facts().Facts;
        var read = new GameRecipes(facts, inv.SerializedFields(), units, kept.Contains, kept.Contains).Run();
        Lines(Path.Combine(folder, "recipes.txt"), read.Lines);
        File.WriteAllText(Path.Combine(folder, "recipes.json"), RecipeJson.Strings(read.Made));
        File.WriteAllText(Path.Combine(folder, "templates.json"), RecipeJson.Templates(read.Templates));
        File.WriteAllText(Path.Combine(folder, "literal-lists.json"), RecipeJson.LiteralLists(read.LiteralLists));
        Console.WriteLine($"OURS    {read.Summary.Trim()} [{sw.Elapsed.TotalSeconds:F1}s]");
        return 0;
    }

    // --census: what the walk of the MonoBehaviours hands over, by family, to size what an inventory must hold — distinct strings against all of them.
    private static int Census(string data)
    {
        var sw = System.Diagnostics.Stopwatch.StartNew();
        long texts = 0, assets = 0, prims = 0, arrayPrims = 0, primPathChars = 0, primValueChars = 0, textValueChars = 0, textPathChars = 0, textFieldChars = 0, textOfChars = 0;
        var primPaths = new HashSet<string>(StringComparer.Ordinal); var primValues = new HashSet<string>(StringComparer.Ordinal); var pathSets = new HashSet<string>(StringComparer.Ordinal);
        var textValues = new HashSet<string>(StringComparer.Ordinal); var textFields = new HashSet<string>(StringComparer.Ordinal); var textOfs = new HashSet<string>(StringComparer.Ordinal);
        var array = new System.Text.RegularExpressions.Regex(@"\[\d+\]");
        MonoBehaviourFields.Read(data, f =>
        {
            if (!f.Value.Any(char.IsLetter)) return;
            texts++; textValueChars += f.Value.Length; textValues.Add(f.Value);
            string of = $"{f.File}/{f.ObjectName}/{f.PathId}"; textOfChars += of.Length; textOfs.Add(of);
            textFieldChars += f.Path.Length; textFields.Add(f.Path);
        }, null, null, p =>
        {
            assets++;
            var sig = new System.Text.StringBuilder();
            foreach (var kv in p.Values)
            {
                prims++; primPathChars += kv.Key.Length; primValueChars += kv.Value.Length;
                if (array.IsMatch(kv.Key)) arrayPrims++;
                primPaths.Add(kv.Key); primValues.Add(kv.Value); sig.Append(kv.Key).Append((char)1);
            }
            pathSets.Add(sig.ToString());
        });
        Console.WriteLine($"CENSUS  assets {assets:N0}; primitives {prims:N0} ({arrayPrims:N0} inside arrays); distinct paths {primPaths.Count:N0} ({primPathChars:N0} chars); distinct values {primValues.Count:N0} ({primValueChars:N0} chars); distinct path SETS {pathSets.Count:N0}");
        Console.WriteLine($"CENSUS  texts {texts:N0}: distinct values {textValues.Count:N0} ({textValueChars:N0} chars); distinct field paths {textFields.Count:N0} ({textFieldChars:N0} chars); distinct objects {textOfs.Count:N0} ({textOfChars:N0} chars) [{sw.Elapsed.TotalSeconds:F1}s, heap {GC.GetTotalMemory(false) / 1048576:N0} MB]");
        return 0;
    }

    // --memory <limit in MB>: what reading the inventory and the units takes. The process watches its own working set and STOPS, saying so,
    // when it passes the limit announced beforehand: a game is never read past what was announced.
    private static int Memory(string game, string data, long limitMb)
    {
        var process = System.Diagnostics.Process.GetCurrentProcess();
        string stage = "start";
        var watch = new Thread(() =>
        {
            while (true)
            {
                process.Refresh();
                if (process.WorkingSet64 > limitMb * 1048576)
                {
                    Console.WriteLine($"STOPPED at {process.WorkingSet64 / 1048576:N0} MB, over the {limitMb:N0} MB announced, during: {stage}");
                    Environment.Exit(3);
                }
                Thread.Sleep(250);
            }
        }) { IsBackground = true };
        watch.Start();
        long Mb(long b) => b / 1048576;
        var sw = System.Diagnostics.Stopwatch.StartNew();
        stage = "inventory";
        var inv = GameInventory.Read(game, data, GameInventory.MemoryLeft());
        long values = inv.Sources.Sum(x => (long)x.Values.Count);
        process.Refresh();
        Console.WriteLine($"MEMORY  inventory: {inv.Sources.Count:N0} sources, {values:N0} texts, {inv.Assets.Count:N0} assets, {inv.Assets.Sum(a => (long)a.Count):N0} primitives; peak working set {Mb(process.PeakWorkingSet64):N0} MB, retained {Mb(GC.GetTotalMemory(true)):N0} MB [{sw.Elapsed.TotalSeconds:F1}s]");
        stage = "units";
        var units = GameUnits.Of(inv);
        process.Refresh();
        Console.WriteLine($"MEMORY  units: {units.Count:N0} units, {units.Sum(u => (long)u.Texts.Count):N0} texts; peak working set {Mb(process.PeakWorkingSet64):N0} MB, retained {Mb(GC.GetTotalMemory(true)):N0} MB [{sw.Elapsed.TotalSeconds:F1}s]");
        GC.KeepAlive(inv);
        return 0;
    }

    // --extract-all <folder>: the extraction written from EVERY unit of the game taken as shown and as kept (no question asked, none replayed): what
    // the writing does with the texts of games that have no record. units-witness --extract writes the prototype's.
    private static int ExtractAll(string game, string data, string folder)
    {
        var sw = System.Diagnostics.Stopwatch.StartNew();
        Directory.CreateDirectory(folder);
        var inv = GameInventory.Read(game, data, GameInventory.MemoryLeft());
        var units = GameUnits.Of(inv);
        var facts = (CodeReaders.For(game, data) ?? throw new InvalidOperationException("no reader reads this game's code")).Facts().Facts;
        var tokens = GameTokens.Find(facts, units).Tokens;
        var markup = GameTokens.MarkupReplacements(facts, units, tokens);
        string UnitsJson(IEnumerable<GameUnit> list) => Newtonsoft.Json.JsonConvert.SerializeObject(list.Select(u => new { u.Id, u.Texts, u.Last, u.Path, u.Asset }).ToList());
        File.WriteAllText(Path.Combine(folder, "shown.json"), UnitsJson(units));
        File.WriteAllText(Path.Combine(folder, "kept.json"), UnitsJson(units));
        var extracted = GameExtraction.Build(units, units, units, facts, GameKeys.Of(facts, tokens, markup), inv.SerializedFields());
        File.WriteAllText(Path.Combine(folder, "extracted-ours.json"), RecipeJson.Strings(extracted.Keys));
        File.WriteAllText(Path.Combine(folder, "extracted-units-ours.json"), RecipeJson.Map(extracted.Units));
        Console.WriteLine($"OURS    extracted {extracted.Keys.Count} keys ({extracted.AddedByRecipes} by recipes, {extracted.WrittenAsFormat} as written), {extracted.Units.Count} units [{sw.Elapsed.TotalSeconds:F1}s, peak {System.Diagnostics.Process.GetCurrentProcess().PeakWorkingSet64 / 1048576} MB]");
        return 0;
    }

    // --cold-replay <record folder> <out file> [--language L] [--target T] [--game-name N] [--steam-id I]: the whole cold chain in ONE command, from the game's files
    // and the records of the prototype to the file a cold translation leaves. Writes only the file given, never in the record's folder.
    private static int ColdReplay(string game, string[] args)
    {
        int at = Array.IndexOf(args, "--cold-replay");
        string recordFolder = args[at + 1], outFile = args[at + 2];
        string Opt(string name, string def) { int i = Array.IndexOf(args, name); return i >= 0 && i + 1 < args.Length ? args[i + 1] : def; }
        if (Path.GetFullPath(outFile).StartsWith(Path.GetFullPath(recordFolder), StringComparison.OrdinalIgnoreCase)) { Console.WriteLine("REFUSED the output is inside the record's folder"); return 2; }
        var record = new PrototypeRecord(recordFolder);
        string uuid = System.Text.Json.JsonDocument.Parse(File.ReadAllBytes(record.Translations)).RootElement.GetProperty("_uuid").GetString()!;
        var sw = System.Diagnostics.Stopwatch.StartNew();
        var result = ColdChain.Run(new ColdChainInput(game, record, Opt("--game-name", "Game"), Opt("--steam-id", null!), Opt("--language", "English"), Opt("--target", "French"), uuid));
        File.WriteAllText(outFile, result.File.Json);
        foreach (var l in result.Steps) Console.WriteLine("CHAIN   " + l);
        foreach (var sk in result.File.Skipped.Take(5)) Console.WriteLine("        LEFT OUT " + sk.Key.Replace("\n", "\\n") + " - " + sk.Why);
        foreach (var n in result.File.Notes.Take(5)) Console.WriteLine("        NOTE " + n);
        Console.WriteLine($"DONE    [{sw.Elapsed.TotalSeconds:F1}s, peak {System.Diagnostics.Process.GetCurrentProcess().PeakWorkingSet64 / 1048576} MB]");
        return 0;
    }

    // --cold-asked <record folder> <out file> <ledger folder> [--stop-after N] [--pass P] [--game-name N] [--steam-id I]: the same chain as --cold-replay, every question
    // asked through PassAsker (the ledger, the guard, then a model stand-in that answers from the record by the exact question). --stop-after N makes the guard see a
    // running game after N questions put to the model: the pass stops there, and run again with the same --pass it asks only what is left.
    private static int ColdAsked(string game, string[] args)
    {
        int at = Array.IndexOf(args, "--cold-asked");
        string recordFolder = args[at + 1], outFile = args[at + 2], ledgerFolder = args[at + 3];
        string Opt(string name, string def) { int i = Array.IndexOf(args, name); return i >= 0 && i + 1 < args.Length ? args[i + 1] : def; }
        if (Path.GetFullPath(outFile).StartsWith(Path.GetFullPath(recordFolder), StringComparison.OrdinalIgnoreCase) || Path.GetFullPath(ledgerFolder).StartsWith(Path.GetFullPath(recordFolder), StringComparison.OrdinalIgnoreCase))
        { Console.WriteLine("REFUSED the output or the ledger is inside the record's folder"); return 2; }
        int stopAfter = int.Parse(Opt("--stop-after", int.MaxValue.ToString())), pass = int.Parse(Opt("--pass", "1"));
        var record = new PrototypeRecord(recordFolder);
        string uuid = System.Text.Json.JsonDocument.Parse(File.ReadAllBytes(record.Translations)).RootElement.GetProperty("_uuid").GetString()!;
        bool mainPass = args.Contains("--main-pass");
        var model = new PrototypeModel(record, byQuestion: mainPass);
        var ledger = new QuestionLedger(ledgerFolder);
        // --seed-earlier: the translation step already holds the plain answers an EARLIER pass left (the prototype's own), as the second pass of a game does
        if (args.Contains("--seed-earlier"))
            foreach (var (question, reply) in RecordedAnswers.ReadGlossary(record.Answers).Where(p => !p.Key.Contains(LineQuestion.NoteMark)))
                ledger.Append(new LedgerEntry("translation", 0, PrototypeModel.Name, "none", PrototypeModel.Rule, question, reply));
        int modelCalls = 0;
        var person = new CancellationTokenSource();   // the stop: after N model calls the person stops the pass, to prove that what was answered is kept
        var guard = new PassGuard(person.Token);
        // --unanswered <file>: every question the record could not answer, whole, under its step (what the counts "nobody could answer" are made of)
        string unansweredFile = Opt("--unanswered", "");
        var noRecord = unansweredFile.Length > 0 ? new StreamWriter(unansweredFile, false, new System.Text.UTF8Encoding(false)) : null;
        var answers = ColdChainAnswers.Asked(step => new PassAsker(ledger, step, PrototypeModel.Name, "none", PrototypeModel.Rule, pass, guard, q =>
        {
            modelCalls++;
            string reply;
            try { reply = model.Answer(step, q); }
            catch (QuestionNotRecorded) when (noRecord is not null) { noRecord.WriteLine("@@ " + step + "\n" + q + "\n@@ end"); throw; }
            if (modelCalls >= stopAfter) person.Cancel();
            return reply;
        }) { Reads = reply => PassReplies.Why(step, reply) }, askFamilies: false, mainPass: mainPass);
        var sw = System.Diagnostics.Stopwatch.StartNew();
        try
        {
            // the languages and the name the record's questions were asked with come from its own file: a record in another language holds other questions, and « French » over a Hindi record answers none of them
            var header = System.Text.Json.JsonDocument.Parse(File.ReadAllBytes(record.Translations)).RootElement;
            string Said(string name, string def) => header.TryGetProperty(name, out var v) && v.ValueKind == System.Text.Json.JsonValueKind.String && v.GetString() is { Length: > 0 } text ? text : def;
            string source = Opt("--language", Said("_source_language", "English")), target = Opt("--target", Said("_target_language", "French"));
            string name = Opt("--game-name", header.TryGetProperty("_game", out var g) && g.ValueKind == System.Text.Json.JsonValueKind.Object && g.TryGetProperty("name", out var n) && n.GetString() is { Length: > 0 } said ? said : "Game");
            Console.WriteLine($"RECORD  {source} -> {target}");
            var result = ColdChain.Run(new ColdChainInput(game, record, name, Opt("--steam-id", null!), source, target, uuid, Guard: guard, Answers: answers, Phases: args.Contains("--profile") ? new TimingSink(sw) : null));
            File.WriteAllText(outFile, result.File.Json);
            File.WriteAllText(outFile + ".units.json", Newtonsoft.Json.JsonConvert.SerializeObject(result.Extracted.Units.ToDictionary(p => p.Key, p => p.Value)));
            foreach (var l in result.Steps) Console.WriteLine("CHAIN   " + l);
            Console.WriteLine($"FILE    {result.File.Lines.Count} lines, {result.File.Skipped.Count} left out");
            foreach (var sk in result.File.Skipped) Console.WriteLine("LEFTOUT " + sk.Key.Replace("\n", "\\n") + " | " + sk.Why);
        }
        catch (OperationCanceledException) { Console.WriteLine("STOPPED by the person after " + modelCalls + " model calls"); }
        foreach (var (step, asked, reused, unanswered) in answers.Counts()) Console.WriteLine($"STEP    {step}: asked {asked}, already answered {reused}, nobody could answer {unanswered}");
        noRecord?.Dispose();
        Console.WriteLine($"DONE    [{sw.Elapsed.TotalSeconds:F1}s] model calls {modelCalls}");
        return 0;
    }

    // --families-roundtrip <hypotheses.json>: the families a model gave (recorded), written back as the answers they stand for, and read by Families — the windows'
    // answers, the merge's groups and the code assemblies' replies — must give the recorded families again, field for field.
    private static int FamiliesRoundTrip(string path)
    {
        var recorded = RecordedFamilies.Read(path);
        bool IsCode(RecordedFamily f) => f.Name.StartsWith("code:", StringComparison.Ordinal) && f.Members.Count == 1 && f.Members[0] == f.Name && f.How == "string literals of the code, by what uses them";
        var code = recorded.Where(IsCode).ToList();
        var windowed = recorded.Where(f => !IsCode(f)).ToList();
        var originals = windowed.Where(f => f.Parts is not null).SelectMany(f => f.Parts!).Concat(windowed.Where(f => f.Parts is null)).ToList();

        string Q(string s) => System.Text.Json.JsonSerializer.Serialize(s);
        string Fam(RecordedFamily f, Func<string, string> member) => "{\"name\":" + Q(f.Name) + ",\"members\":[" + string.Join(",", f.Members.Select(m => Q(member(m)))) + "],\"how_it_stores_texts\":" + Q(f.How)
            + ",\"holds_source_language_player_text\":" + Q(f.Holds) + ",\"where\":" + Q(f.Where) + ",\"what_tells_it\":" + Q(f.WhatTells) + ",\"what_would_confirm\":" + Q(f.Confirm) + "}";
        string Describe(RecordedFamily f) => $"{f.Name}|{string.Join(",", f.Members)}|{f.Holds}|{f.How}|{f.Where}|{f.WhatTells}|{f.Confirm}|{f.MergedFrom}|{string.Join("+", (f.Parts ?? Array.Empty<RecordedFamily>()).Select(p => p.Name))}";

        // 1. a window's answer: every original family, its members under short ids
        var names = originals.SelectMany(f => f.Members).Distinct().OrderBy(n => n, StringComparer.Ordinal).ToList();
        var idOf = names.Select((n, i) => (n, "C" + (i + 1))).ToDictionary(p => p.n, p => p.Item2);
        var nameOf = idOf.ToDictionary(p => p.Value, p => p.Key);
        var read = Families.ReadWindow("{\"families\":[" + string.Join(",", originals.Select(f => Fam(f, m => idOf[m]))) + "]}", nameOf);
        int readDiff = originals.Zip(read.Families, (a, b) => Describe(a) == Describe(b) ? 0 : 1).Sum() + Math.Abs(originals.Count - read.Families.Count);
        Console.WriteLine($"FAMILIES window answers: {originals.Count} families written as an answer, {read.Families.Count} read back, {readDiff} differing, unknown ids {read.UnknownIds.Count}, unreadable {read.Unreadable ?? "no"}");

        // 2. the merge: the groups the recorded merged families stand for
        var merged = windowed.Where(f => f.Parts is not null).ToList();
        var ordered = merged.SelectMany(f => f.Parts!).Concat(windowed.Where(f => f.Parts is null)).ToList();
        var index = new Dictionary<RecordedFamily, string>(ReferenceEqualityComparer.Instance as IEqualityComparer<RecordedFamily>);
        for (int i = 0; i < ordered.Count; i++) index[ordered[i]] = "F" + (i + 1);
        string groups = "{\"groups\":[" + string.Join(",", merged.Select(f => "{\"name\":" + Q(f.Name) + ",\"ids\":[" + string.Join(",", f.Parts!.Select(p => Q(index[p]))) + "]}")) + "]}";
        var result = Families.Merge(ordered, groups, out var unreadable);
        int mergeDiff = windowed.Zip(result, (a, b) => Describe(a) == Describe(b) ? 0 : 1).Sum() + Math.Abs(windowed.Count - result.Count);
        Console.WriteLine($"FAMILIES merge: {merged.Count} groups over {ordered.Count} families -> {result.Count} (recorded {windowed.Count}), {mergeDiff} differing, unreadable {unreadable ?? "no"}");
        foreach (var (a, b) in windowed.Zip(result).Where(p => Describe(p.First) != Describe(p.Second)).Take(3)) { Console.WriteLine($"        recorded {Describe(a)}"); Console.WriteLine($"        ours     {Describe(b)}"); }

        // 3. the code assemblies: a family of one member each
        int codeDiff = code.Count(f => Describe(Families.OfCode(f.Name, f.Holds == "yes")) != Describe(f));
        Console.WriteLine($"FAMILIES code: {code.Count} assemblies, {codeDiff} differing");
        return readDiff + mergeDiff + codeDiff == 0 ? 0 : 1;
    }

    // --derived-compare <extracted.json> <answers.json>: the texts DerivedLines says are derived must be the ones the prototype's answers do not hold plainly.
    private static int DerivedCompare(string extractedPath, string answersPath)
    {
        var keys = System.Text.Json.JsonSerializer.Deserialize<List<string>>(File.ReadAllBytes(extractedPath))!;
        var answers = System.Text.Json.JsonSerializer.Deserialize<Dictionary<string, string>>(File.ReadAllBytes(answersPath))!;
        var plain = answers.Keys.Where(k => !k.Contains('\u0001')).ToHashSet(StringComparer.Ordinal);
        var derived = DerivedLines.Of(keys);
        var termAlone = new System.Text.RegularExpressions.Regex(@"^\*[^*{}\[\]<>\n]+\*$");
        var asked = keys.Where(k => !derived.IsDerived(k) && !termAlone.IsMatch(k)).ToList();
        var derivedKeys = keys.Where(derived.IsDerived).ToList();
        Console.WriteLine($"DERIVED {keys.Count} texts: raw {derived.Raw.Count}, stored {derived.Stored.Count}, braced {derived.Braced.Count}, decorated {derived.Decorated.Count}; terms alone {keys.Count(termAlone.IsMatch)}; to ask {asked.Count}");
        Console.WriteLine($"DERIVED the answers hold {plain.Count} plain keys: to ask AND answered {asked.Count(plain.Contains)}, to ask and NOT answered {asked.Count(k => !plain.Contains(k))}, derived AND answered {derivedKeys.Count(plain.Contains)}, answered and not an extracted text {plain.Count(k => !keys.Contains(k))}");
        foreach (var k in asked.Where(k => !plain.Contains(k)).Take(6)) Console.WriteLine("        to ask, no answer: " + k.Replace("\n", "\\n"));
        foreach (var k in derivedKeys.Where(plain.Contains).Take(6)) Console.WriteLine("        derived but answered: " + k.Replace("\n", "\\n"));
        return 0;
    }

    // --lines-compare <extracted.json> <answers.json> <tokens.json> <target language>: the notes LineQuestion writes against the keys the prototype answered under.
    private static int LinesCompare(string extractedPath, string answersPath, string tokensPath, string target)
    {
        var keys = System.Text.Json.JsonSerializer.Deserialize<List<string>>(File.ReadAllBytes(extractedPath))!;
        var answers = System.Text.Json.JsonSerializer.Deserialize<Dictionary<string, string>>(File.ReadAllBytes(answersPath))!;
        var tokens = LineQuestion.Ordered(System.Text.Json.JsonSerializer.Deserialize<List<string>>(File.ReadAllBytes(tokensPath))!);
        var noted = answers.Keys.Where(k => k.Contains(LineQuestion.NoteMark)).Select(LineQuestion.Split).ToList();
        string read = LineQuestion.ReadNote(target);
        int tokenOk = 0, tokenBad = 0, readOk = 0, other = 0;
        var families = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var (line, note) in noted)
        {
            if (note!.StartsWith("In this text, [!STR*", StringComparison.Ordinal))
            {
                // the note holds the token's, perhaps beside others (an entry's before, a term's after)
                if (note.Split('\n').Contains(LineQuestion.TokenNote(line, tokens) ?? "\0")) tokenOk++;
                else { tokenBad++; Console.WriteLine("        token note differs: " + line.Replace("\n", "\\n") + " | " + note.Replace("\n", "\\n")); }
            }
            else if (note == read) readOk++;
            else { other++; string family = note.Length > 24 ? note.Substring(0, 24) : note; families[family] = families.GetValueOrDefault(family) + 1; }
        }
        // every text that holds a token should have its note asked under
        var withToken = keys.Where(k => LineQuestion.TokenNote(k, tokens) is not null).ToList();
        int answeredWithNote = withToken.Count(k => answers.ContainsKey(LineQuestion.Key(k, LineQuestion.TokenNote(k, tokens))));
        Console.WriteLine($"LINES {noted.Count} noted answers: token note exactly ours {tokenOk}, differing {tokenBad}; read note exactly ours {readOk}; other notes (entries, terms, names, lexicon: not ported yet) {other}");
        Console.WriteLine($"LINES {withToken.Count} extracted texts hold a token, {answeredWithNote} of them are answered under their token note");
        return tokenBad == 0 ? 0 : 1;
    }

    // --glossary-compare <extracted.json> <answers.json> <glossary.json> <target language>: the terms and the questions GlossaryQuestions builds against what the prototype asked and kept.
    private static int GlossaryCompare(string extractedPath, string answersPath, string glossaryPath, string target)
    {
        var keys = System.Text.Json.JsonSerializer.Deserialize<List<string>>(File.ReadAllBytes(extractedPath))!;
        var answers = System.Text.Json.JsonSerializer.Deserialize<Dictionary<string, string>>(File.ReadAllBytes(answersPath))!;
        var kept = System.Text.Json.JsonSerializer.Deserialize<Dictionary<string, string>>(File.ReadAllBytes(glossaryPath))!;
        var derived = DerivedLines.Of(keys);
        var termSyntax = TermDelimiters.Find(keys, Array.Empty<string>())?.Syntax ?? TermSyntax.None;
        var holders = GlossaryQuestions.Holders(keys, termSyntax);
        Func<string, string?> mainPass = k => answers.TryGetValue(k, out var a) ? a : null;
        int exact = 0, differ = 0, notAsked = 0;
        foreach (var h in holders)
        {
            string key = LineQuestion.Key(GlossaryQuestions.Question(h), GlossaryQuestions.Note(h, target, mainPass, termSyntax));
            if (answers.ContainsKey(key)) exact++;
            else if (kept.ContainsKey(h.Id)) { notAsked++; }
            else { differ++; Console.WriteLine("        no such question: " + h.Id + " " + h.Kind); }
        }
        var heldIds = holders.Select(h => h.Id).ToHashSet(StringComparer.Ordinal);
        Console.WriteLine($"GLOSSARY {holders.Count} holders ({holders.Count(h => h.Kind == TermKind.BetweenDelimiters)} between delimiters, {holders.Count(h => h.Kind == TermKind.WordOfNames)} words of names); the prototype kept {kept.Count} words, {kept.Keys.Count(heldIds.Contains)} of them for our holders, {kept.Keys.Count(k => !heldIds.Contains(k))} for terms we do not find");
        Console.WriteLine($"GLOSSARY questions: exactly a key of answers.json {exact}, kept but under another note {notAsked}, kept by neither {differ}");
        foreach (var h in holders.Where(h => !answers.ContainsKey(LineQuestion.Key(GlossaryQuestions.Question(h), GlossaryQuestions.Note(h, target, mainPass, termSyntax))) && kept.ContainsKey(h.Id)).Take(3))
        {
            string ours = GlossaryQuestions.Note(h, target, mainPass, termSyntax);
            string? theirs = answers.Keys.Where(k => k.StartsWith(GlossaryQuestions.Question(h) + LineQuestion.NoteMark, StringComparison.Ordinal)).Select(k => LineQuestion.Split(k).Note).FirstOrDefault();
            Console.WriteLine("        ours:   " + ours); Console.WriteLine("        theirs: " + (theirs ?? "(no answer under that term)"));
        }
        return 0;
    }

    // --derived-verify <extracted.json> <translations-cold.json>: each derived text of an extraction, made from its source's line in the file the prototype WROTE, must be the line the file holds for it.
    private static int DerivedVerify(string extractedPath, string filePath)
    {
        var keys = System.Text.Json.JsonSerializer.Deserialize<List<string>>(File.ReadAllBytes(extractedPath))!;
        var lines = new Dictionary<string, string>(StringComparer.Ordinal);
        using (var doc = System.Text.Json.JsonDocument.Parse(File.ReadAllBytes(filePath)))
            foreach (var p in doc.RootElement.EnumerateObject())
                if (p.Value.ValueKind == System.Text.Json.JsonValueKind.Object && p.Value.TryGetProperty("v", out var v) && v.ValueKind == System.Text.Json.JsonValueKind.String) lines[p.Name] = v.GetString()!;
        var derived = DerivedLines.Of(keys);
        // what the file holds for the SOURCES only: a derived text is made from them, never from itself
        var sourcesOnly = lines.Where(p => !derived.IsDerived(p.Key)).ToDictionary(p => p.Key, p => p.Value, StringComparer.Ordinal);
        var made = derived.Translate(k => sourcesOnly.TryGetValue(k, out var t) ? t : null);
        int same = 0, different = 0, absent = 0;
        string Kind(string k) => derived.Stored.ContainsKey(k) ? "stored" : derived.Raw.ContainsKey(k) ? "raw" : derived.Braced.ContainsKey(k) ? "braced" : "decorated";
        var perKind = new Dictionary<string, (int Same, int Different)>();
        foreach (var (k, t) in made)
        {
            if (!lines.TryGetValue(k, out var held)) { absent++; continue; }
            var (s0, d0) = perKind.GetValueOrDefault(Kind(k));
            if (held == t) { same++; perKind[Kind(k)] = (s0 + 1, d0); }
            else { different++; perKind[Kind(k)] = (s0, d0 + 1); if (different <= 3) Console.WriteLine("        " + Kind(k) + " differs: " + k.Replace("\n", "\\n") + " | file: " + held.Replace("\n", "\\n") + " | ours: " + t.Replace("\n", "\\n")); }
        }
        Console.WriteLine($"VERIFY {keys.Count} texts, {derived.Stored.Count + derived.Raw.Count + derived.Braced.Count + derived.Decorated.Count} derived (stored {derived.Stored.Count}, raw {derived.Raw.Count}, braced {derived.Braced.Count}, decorated {derived.Decorated.Count}); made {made.Count}: same as the file {same}, different {different}, not in the file {absent}; " + string.Join(", ", perKind.Select(p => $"{p.Key} {p.Value.Same}/{p.Value.Same + p.Value.Different}")));
        return 0;
    }

    // --source-left-compare <extracted.json> <answers.json> <source-left.txt>: the texts whose answer is still in the source language, read from the file's own words, against the rows the prototype wrote.
    private static int SourceLeftCompare(string extractedPath, string answersPath, string rowsPath)
    {
        var keys = System.Text.Json.JsonSerializer.Deserialize<List<string>>(File.ReadAllBytes(extractedPath))!;
        var answers = System.Text.Json.JsonSerializer.Deserialize<Dictionary<string, string>>(File.ReadAllBytes(answersPath))!;
        var derived = DerivedLines.Of(keys);
        var flagged = SourceSideWords.Flagged(keys, derived.IsDerived, k => answers.TryGetValue(k, out var t) ? t : null).Select(p => p.Key).ToHashSet(StringComparer.Ordinal);
        var rows = File.Exists(rowsPath)
            ? File.ReadAllLines(rowsPath).Where(l => l.Length > 0 && !l.StartsWith("  ", StringComparison.Ordinal)).Select(l => l.Replace("\u23ce", "\n")).ToHashSet(StringComparer.Ordinal)
            : new HashSet<string>(StringComparer.Ordinal);
        Console.WriteLine($"SOURCE-LEFT flagged by us {flagged.Count}, rows of the prototype {rows.Count}, both {flagged.Count(rows.Contains)}, only ours {flagged.Count(k => !rows.Contains(k))}, only theirs {rows.Count(k => !flagged.Contains(k))}");
        foreach (var k in flagged.Where(k => !rows.Contains(k)).Take(3)) Console.WriteLine("        only ours: " + k.Replace("\n", "\\n") + " | " + answers[k].Replace("\n", "\\n"));
        foreach (var k in rows.Where(k => !flagged.Contains(k)).Take(3)) Console.WriteLine("        only theirs: " + k.Replace("\n", "\\n"));
        return 0;
    }

    private static int WitnessProof(string oursPath, string theirsPath)
    {

            static Dictionary<string, (string V, bool Term)> Lines(string path)
            {
                var found = new Dictionary<string, (string, bool)>(StringComparer.Ordinal);
                using var doc = System.Text.Json.JsonDocument.Parse(File.ReadAllBytes(path));
                // a file of the old shape (the prototype's) holds its templates' slots WITH their form (`[!L*a:t4=b]`); the format 2 holds the form on the entries' lines, the slot without it (`[!L*a=b]`):
                // the old lines are put in the format 2's form before they are compared, so that only a real difference counts
                var oldTemplates = doc.RootElement.TryGetProperty("_lists", out var lists) && lists.ValueKind == System.Text.Json.JsonValueKind.Object && lists.TryGetProperty("templates", out var templates)
                    ? templates.EnumerateObject().Select(t => t.Name).ToHashSet(StringComparer.Ordinal) : new HashSet<string>();
                var slot = new System.Text.RegularExpressions.Regex(@"\[!L\*([^\]:=*]+)(\*)?(?::([^\]=]+))?(?:=([^\]]+))?\]");
                foreach (var p in doc.RootElement.EnumerateObject())
                    if (p.Value.ValueKind == System.Text.Json.JsonValueKind.Object && p.Value.TryGetProperty("v", out var v) && v.ValueKind == System.Text.Json.JsonValueKind.String)
                    {
                        string text = v.GetString()!;
                        if (oldTemplates.Contains(p.Name)) text = slot.Replace(text, m => "[!L*" + m.Groups[1].Value + m.Groups[2].Value + (m.Groups[4].Success ? "=" + m.Groups[4].Value : "") + "]");
                        found[p.Name] = (text, p.Value.TryGetProperty("term", out var t) && t.ValueKind == System.Text.Json.JsonValueKind.True);
                    }
                return found;
            }

            var ours = Lines(oursPath);
            var theirs = Lines(theirsPath);
            int same = ours.Count(p => theirs.TryGetValue(p.Key, out var t) && t.V == p.Value.V);
            var different = ours.Where(p => theirs.TryGetValue(p.Key, out var t) && t.V != p.Value.V).Select(p => p.Key).ToList();
            var moreTerms = ours.Where(p => !theirs.ContainsKey(p.Key) && p.Value.Term).Select(p => p.Key).ToList();
            var moreOther = ours.Where(p => !theirs.ContainsKey(p.Key) && !p.Value.Term).Select(p => p.Key).ToList();
            var missing = theirs.Keys.Where(k => !ours.ContainsKey(k)).ToList();
            Console.WriteLine($"PROOF   ours {ours.Count} lines, the prototype's {theirs.Count}: identical {same}, term lines of the format {moreTerms.Count}, other lines only ours {moreOther.Count}, a different line {different.Count}, only the prototype's {missing.Count}");
            foreach (var k in different.Take(Environment.GetEnvironmentVariable("UGT_PROOF_ALL") is null ? 10 : int.MaxValue)) Console.WriteLine("        different: " + k.Replace("\n", "\n"));
            foreach (var k in moreOther.Take(Environment.GetEnvironmentVariable("UGT_PROOF_ALL") is null ? 10 : int.MaxValue)) Console.WriteLine("        only ours: " + k.Replace("\n", "\n"));
            foreach (var k in missing.Take(Environment.GetEnvironmentVariable("UGT_PROOF_ALL") is null ? 10 : int.MaxValue)) Console.WriteLine("        only theirs: " + k.Replace("\n", "\n"));
            return 0;
            }

    // --replay-pass <game folder> <a COPY of the game's smart folder> <game name> <source> <target> <model> [<phase to stop at the end of>]: the chain of the product, replayed from the answers a real pass kept. Every question goes
    // through the same door (the ledger, the guard) and one the ledger does not hold is NOT asked: it is counted as unanswered and the chain goes on. No server exists here, nothing can be sent.
    private static string PlanData(string game) => Directory.GetDirectories(game, "*_Data").First(d => File.Exists(Path.Combine(d, "globalgamemanagers")) || File.Exists(Path.Combine(d, "data.unity3d")));

    private static int ReplayPass(string[] args)
    {
        string game = args[1], folder = args[2], name = args[3], source = args[4], target = args[5], model = args[6];
        var ledger = new QuestionLedger(folder);
        var context = new PassContext(name, source, target);
        var calibration = new StoredCalibration(StoredCalibration.PathIn(folder), model);
        var guard = new PassGuard();
        var answers = ColdChainAnswers.Asked(step => new PassAsker(ledger, step, model, "recommended", PassSteps.RuleOf(PassSteps.Of(step)!, context), 1, guard,
            question => throw new QuestionNotRecorded(question, "the kept answers", null, 0, "replay: the ledger does not hold it")), askFamilies: true, mainPass: true);
        var phases = new PhaseWriter(folder, SmartOperations.Extraction, kind => model + "/recommended");
        ColdChainResult result;
        try { result = ColdChain.Run(new ColdChainInput(game, new PrototypeRecord(folder), name, null, source, target, Guid.NewGuid().ToString(), Guard: guard, Answers: answers, Calibration: calibration, Phases: phases, StopAfter: args.Length > 7 ? args[7] : null)); }
        catch (PhaseReachedStop reached)
        {
            foreach (var line in reached.Steps) Console.WriteLine("CHAIN   " + (line.Length > 300 ? line.Substring(0, 300) + "…" : line));
            Console.WriteLine("STOPPED at the end of " + reached.Phase);
            foreach (var st in PhaseStates.Of(SmartOperations.Extraction, folder)) Console.WriteLine($"PHASE   {st.Phase.Id}: {st.State}{(st.Record is { } r ? $" · {r.Count} · taken {r.Taken} given {r.Given} · {r.Summary.Substring(0, Math.Min(70, r.Summary.Length))}" : "")}{(st.WhyNotNow is { } w ? " · " + w : "")}");
            return 0;
        }

        foreach (var line in result.Steps) Console.WriteLine("CHAIN   " + (line.Length > 400 ? line.Substring(0, 400) + "…" : line));
        Console.WriteLine($"FILE    {result.File.Lines.Count} lines, {result.File.Skipped.Count} left out");
        foreach (var (step, asked, reused, unanswered) in answers.Counts()) Console.WriteLine($"STEP    {step}: asked {asked}, reused {reused}, unanswered {unanswered}");
        return 0;
    }

    // --cases-compare <the file whose keys are the game's> <the lines before the repass: a file of key -> line, or a translations file> <the prototype's .cases.txt>:
    // the texts we would ask again (shown the prototype's own answer for each) against the rows of the prototype, and the ones kept against its KEPT.
    private static int CasesCompare(string keysPath, string linesPath, string rowsPath)
    {
        static Dictionary<string, string> Read(string path)
        {
            var found = new Dictionary<string, string>(StringComparer.Ordinal);
            using var doc = System.Text.Json.JsonDocument.Parse(File.ReadAllBytes(path));
            foreach (var p in doc.RootElement.EnumerateObject())
            {
                if (p.Name.StartsWith("_", StringComparison.Ordinal) && p.Value.ValueKind == System.Text.Json.JsonValueKind.Array) continue;
                if (p.Value.ValueKind == System.Text.Json.JsonValueKind.String && !p.Name.Contains('')) found[p.Name] = p.Value.GetString()!;
                else if (p.Value.ValueKind == System.Text.Json.JsonValueKind.Object && p.Value.TryGetProperty("v", out var v) && v.ValueKind == System.Text.Json.JsonValueKind.String) found[p.Name] = v.GetString()!;
            }
            return found;
        }

        var keys = Read(keysPath).Keys.ToList();
        var lines = Read(linesPath);
        var theirs = new Dictionary<string, (string Now, bool Kept)>(StringComparer.Ordinal);
        var all = File.ReadAllLines(rowsPath);
        for (int i = 0; i + 2 < all.Length; i++)
        {
            if (all[i].StartsWith("  ", StringComparison.Ordinal) || !all[i + 1].StartsWith("  before:", StringComparison.Ordinal)) continue;
            string now = all[i + 2].Substring("  now:    ".Length);
            bool kept = now.EndsWith("  KEPT", StringComparison.Ordinal);
            theirs[all[i].Replace("⏎", "\n")] = (kept ? now.Substring(0, now.Length - 6) : now, kept);
        }

        var derived = DerivedLines.Of(keys);
        var asked = new List<string>();
        var result = CaseVariantsRepass.Run(keys, derived.IsDerived, new Dictionary<string, string>(lines, StringComparer.Ordinal), "French", (key, note) =>
        {
            asked.Add(key);
            return theirs.TryGetValue(key, out var t) && t.Now != "(no answer)" ? t.Now : null;
        }, TermDelimiters.Find(keys, Array.Empty<string>())?.Syntax ?? TermSyntax.None);
        var ourKept = asked.Where(k => theirs.TryGetValue(k, out var t) && t.Kept).ToList();
        Console.WriteLine($"CASES   asked by us {asked.Count}, rows of the prototype {theirs.Count}, both {asked.Count(theirs.ContainsKey)}, only ours {asked.Count(k => !theirs.ContainsKey(k))}, only theirs {theirs.Keys.Count(k => !asked.Contains(k))}; kept by us {result.Kept}, KEPT by the prototype {theirs.Values.Count(t => t.Kept)}");
        if (Environment.GetEnvironmentVariable("CASES_DUMP") is { Length: > 0 } dump)
        {
            string Key(string x) => UnityGameTranslator.Common.Names.Fold(x.Replace('’', '\'').Trim());
            var fold = keys.GroupBy(Key).ToDictionary(g => g.Key, g => g.ToList());
            var o = new List<string>();
            foreach (var (tag, set) in new[] { ("ONLY-OURS", asked.Where(x => !theirs.ContainsKey(x)).ToList()), ("ONLY-THEIRS", theirs.Keys.Where(x => !asked.Contains(x)).ToList()) })
                foreach (var x in set)
                {
                    o.Add(tag + "\t" + x.Replace("\n", "\n") + "\t" + (lines.TryGetValue(x, out var l) ? l.Replace("\n", "\n") : "(no line)") + (theirs.TryGetValue(x, out var tt) ? "\tTHEIRS now=" + tt.Now + (tt.Kept ? " KEPT" : "") : ""));
                    if (fold.TryGetValue(Key(x), out var group))
                        foreach (var y in group.Where(y => y != x)) o.Add("    variant\t" + y.Replace("\n", "\n") + "\t" + (lines.TryGetValue(y, out var ly) ? ly.Replace("\n", "\n") : "(no line)") + (derived.IsDerived(y) ? "\t[derived]" : ""));
                }

            File.WriteAllLines(dump, o);
        }
        foreach (var k in asked.Where(k => !theirs.ContainsKey(k)).Take(4)) Console.WriteLine("        only ours: " + k.Replace("\n", "\\n"));
        foreach (var k in theirs.Keys.Where(k => !asked.Contains(k)).Take(4)) Console.WriteLine("        only theirs: " + k.Replace("\n", "\\n"));
        return 0;
    }

    // --lexicon-compare <keys file> <lines before> <the prototype's .lexicon.txt>: the words we find split between two translations, against the headers of the prototype's rows (files only).
    private static int LexiconCompare(string keysPath, string linesPath, string rowsPath)
    {
        static Dictionary<string, string> Read(string path)
        {
            var found = new Dictionary<string, string>(StringComparer.Ordinal);
            using var doc = System.Text.Json.JsonDocument.Parse(File.ReadAllBytes(path));
            foreach (var p in doc.RootElement.EnumerateObject())
            {
                if (p.Value.ValueKind == System.Text.Json.JsonValueKind.String && !p.Name.Contains('')) found[p.Name] = p.Value.GetString()!;
                else if (p.Value.ValueKind == System.Text.Json.JsonValueKind.Object && p.Value.TryGetProperty("v", out var v) && v.ValueKind == System.Text.Json.JsonValueKind.String) found[p.Name] = v.GetString()!;
            }
            return found;
        }

        var keys = Read(keysPath).Keys.ToList();
        var lines = Read(linesPath);
        var derived = DerivedLines.Of(keys);
        var plain = keys.Where(k => !derived.IsDerived(k) && lines.TryGetValue(k, out var t) && t != k).Select(k => (Key: k, Line: lines[k])).ToList();
        var names = keys.Where(k => !derived.IsDerived(k) && GameGlossary.IsNameText(k)).Select(k => (Name: k, Words: LexiconSplits.Words(k))).Where(n => n.Words.Count > 0).ToList();
        var ignoredOf = plain.Select(l => (IReadOnlySet<string>)names.Where(n => l.Key.Contains(n.Name, StringComparison.OrdinalIgnoreCase)).SelectMany(n => n.Words).ToHashSet(StringComparer.Ordinal)).ToList();
        var ours = LexiconSplits.Of(plain, i => ignoredOf[i]);
        string Head(string w, string t1, int c1, string t2, int c2) => $"{w}: «{t1}» {c1} / «{t2}» {c2}";
        var oursHeads = ours.Select(s => Head(s.Word, s.T1, s.C1, s.T2, s.C2)).ToHashSet(StringComparer.Ordinal);
        var theirHeads = File.ReadAllLines(rowsPath).Where(l => l.Length > 0 && !l.StartsWith("  ", StringComparison.Ordinal)).ToHashSet(StringComparer.Ordinal);
        var theirWords = theirHeads.Select(h => h.Substring(0, h.IndexOf(':'))).ToHashSet(StringComparer.Ordinal);
        Console.WriteLine($"LEXICON words split by us {ours.Count}, words of the prototype's rows {theirWords.Count}, same word {ours.Count(s => theirWords.Contains(s.Word))}, identical header {oursHeads.Count(theirHeads.Contains)}, only ours {ours.Count(s => !theirWords.Contains(s.Word))}, only theirs {theirWords.Count(w => !ours.Any(s => s.Word == w))}");
        foreach (var s in ours.Where(s => !theirWords.Contains(s.Word)).Take(4)) Console.WriteLine("        only ours: " + Head(s.Word, s.T1, s.C1, s.T2, s.C2));
        foreach (var w in theirWords.Where(w => !ours.Any(s => s.Word == w)).Take(4)) Console.WriteLine("        only theirs: " + theirHeads.First(h => h.StartsWith(w + ":", StringComparison.Ordinal)));
        foreach (var s in ours.Where(s => theirWords.Contains(s.Word) && !theirHeads.Contains(Head(s.Word, s.T1, s.C1, s.T2, s.C2))).Take(3)) Console.WriteLine("        other counts: ours " + Head(s.Word, s.T1, s.C1, s.T2, s.C2) + " | theirs " + theirHeads.First(h => h.StartsWith(s.Word + ":", StringComparison.Ordinal)));
        return 0;
    }

    // --lexicon-questions <keys file> <lines before> <the prototype's .lexicon.json>: the questions we would put (the same split words, our text of the question) against the ones the prototype asked,
    // and how many of ours the record answers "one thing" (the majority of its draws).
    private static int LexiconQuestions(string keysPath, string linesPath, string cachePath)
    {
        static Dictionary<string, string> Read(string path)
        {
            var found = new Dictionary<string, string>(StringComparer.Ordinal);
            using var doc = System.Text.Json.JsonDocument.Parse(File.ReadAllBytes(path));
            foreach (var p in doc.RootElement.EnumerateObject())
            {
                if (p.Value.ValueKind == System.Text.Json.JsonValueKind.String && !p.Name.Contains('')) found[p.Name] = p.Value.GetString()!;
                else if (p.Value.ValueKind == System.Text.Json.JsonValueKind.Object && p.Value.TryGetProperty("v", out var v) && v.ValueKind == System.Text.Json.JsonValueKind.String) found[p.Name] = v.GetString()!;
            }
            return found;
        }

        var cache = new Dictionary<string, List<string>>(StringComparer.Ordinal);
        using (var doc = System.Text.Json.JsonDocument.Parse(File.ReadAllBytes(cachePath)))
            foreach (var p in doc.RootElement.EnumerateObject()) cache[p.Name] = p.Value.EnumerateArray().Select(a => a.GetString() ?? "").ToList();
        var head = new System.Text.RegularExpressions.Regex("^In this video game's (.+?) translation, lines holding the (.+?) word «");
        var first = cache.Keys.Select(k => head.Match(k)).FirstOrDefault(m => m.Success);
        string target = first?.Groups[1].Value ?? "French", source = first?.Groups[2].Value ?? "English";

        var keys = Read(keysPath).Keys.ToList();
        var lines = Read(linesPath);
        var derived = DerivedLines.Of(keys);
        var plain = keys.Where(k => !derived.IsDerived(k) && lines.TryGetValue(k, out var t) && t != k).Select(k => (Key: k, Line: lines[k])).ToList();
        var names = keys.Where(k => !derived.IsDerived(k) && GameGlossary.IsNameText(k)).Select(k => (Name: k, Words: LexiconSplits.Words(k))).Where(n => n.Words.Count > 0).ToList();
        var ignoredOf = plain.Select(l => (IReadOnlySet<string>)names.Where(n => l.Key.Contains(n.Name, StringComparison.OrdinalIgnoreCase)).SelectMany(n => n.Words).ToHashSet(StringComparer.Ordinal)).ToList();
        var splits = LexiconSplits.Of(plain, i => ignoredOf[i]);
        int same = 0, oneThing = 0;
        var missing = new List<string>();
        foreach (var split in splits)
        {
            string q = LexiconQuestion.Of(source, target, split, plain);
            if (cache.TryGetValue(q, out var answers)) { same++; if (answers.Count(a => a == "yes") >= 2) oneThing++; }
            else missing.Add(split.Word);
        }

        int theirsYes = cache.Values.Count(a => a.Count(x => x == "yes") >= 2);
        Console.WriteLine($"LEXQ    {source} -> {target}: questions of the prototype {cache.Count} ({theirsYes} said one thing), ours {splits.Count}, identical text {same} ({oneThing} one thing by their draws), not in the record {missing.Count}");
        if (missing.Count > 0) Console.WriteLine("        not found: " + string.Join(", ", missing.Take(8)));
        return 0;
    }

    // --mixed-compare <keys file> <lines before> <the prototype's .mixed.txt> <target language>: the lines holding a word half in one script, half in another, against the prototype's rows (files only).
    private static int MixedCompare(string keysPath, string linesPath, string rowsPath, string target)
    {
        static Dictionary<string, string> Read(string path)
        {
            var found = new Dictionary<string, string>(StringComparer.Ordinal);
            using var doc = System.Text.Json.JsonDocument.Parse(File.ReadAllBytes(path));
            foreach (var p in doc.RootElement.EnumerateObject())
            {
                if (p.Value.ValueKind == System.Text.Json.JsonValueKind.String && !p.Name.Contains('')) found[p.Name] = p.Value.GetString()!;
                else if (p.Value.ValueKind == System.Text.Json.JsonValueKind.Object && p.Value.TryGetProperty("v", out var v) && v.ValueKind == System.Text.Json.JsonValueKind.String) found[p.Name] = v.GetString()!;
            }
            return found;
        }

        var keys = Read(keysPath).Keys.ToList();
        var lines = Read(linesPath);
        var derived = DerivedLines.Of(keys);
        var scripts = UnityGameTranslator.Common.Writing.ScriptsOf(UnityGameTranslator.Common.Languages.ScriptOf(target));
        var ours = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var k in keys.Where(k => !derived.IsDerived(k) && lines.TryGetValue(k, out var l) && l != k))
        {
            var words = MixedWordsRepass.Of(k, lines[k], scripts).Distinct(StringComparer.Ordinal).ToList();
            if (words.Count > 0) ours[k] = string.Join(", ", words);
        }

        var theirs = new Dictionary<string, string>(StringComparer.Ordinal);
        var all = File.Exists(rowsPath) ? File.ReadAllLines(rowsPath) : Array.Empty<string>();
        for (int i = 0; i + 1 < all.Length; i++)
            if (!all[i].StartsWith("  ", StringComparison.Ordinal) && all[i + 1].StartsWith("  mixed:  ", StringComparison.Ordinal)) theirs[all[i].Replace("⏎", "\n")] = all[i + 1].Substring("  mixed:  ".Length);
        Console.WriteLine($"MIXED   scripts [{string.Join(",", scripts)}]; lines flagged by us {ours.Count}, rows of the prototype {theirs.Count}, both {ours.Count(p => theirs.ContainsKey(p.Key))}, same words {ours.Count(p => theirs.TryGetValue(p.Key, out var w) && w == p.Value)}, only ours {ours.Count(p => !theirs.ContainsKey(p.Key))}, only theirs {theirs.Count(p => !ours.ContainsKey(p.Key))}");
        foreach (var p in ours.Where(p => !theirs.ContainsKey(p.Key)).Take(4)) Console.WriteLine("        only ours: " + p.Key.Replace("\n", "\\n") + " | " + p.Value);
        foreach (var p in theirs.Where(p => !ours.ContainsKey(p.Key)).Take(4)) Console.WriteLine("        only theirs: " + p.Key.Replace("\n", "\\n") + " | " + p.Value);
        // why a row of the prototype is not one of ours: is it a text of the file, a derived one, has it an answer, what a word of it is today
        foreach (var p in theirs.Where(p => !ours.ContainsKey(p.Key)))
            Console.WriteLine($"        WHY {p.Key.Substring(0, Math.Min(30, p.Key.Length)).Replace('\n', ' ')}: key {keys.Contains(p.Key)}, derived {derived.IsDerived(p.Key)}, line {(lines.TryGetValue(p.Key, out var lv) ? (lv == p.Key ? "same as key" : "yes") : "none")}, words now {(lines.TryGetValue(p.Key, out var l2) ? string.Join(",", MixedWordsRepass.Of(p.Key, l2, scripts)) : "-")}");
        return 0;
    }

    // --names-compare <keys file> <the main pass's plain answers> <the prototype's .names.txt>: the names whose translation most of their citing lines do not hold, with how many hold it,
    // against the prototype's rows ("name / before: x (2/4) / now: y (2/4) KEPT"); the answer asked again is the prototype's own (files only).
    private static int NamesCompare(string keysPath, string answersPath, string rowsPath)
    {
        static Dictionary<string, string> Read(string path)
        {
            var found = new Dictionary<string, string>(StringComparer.Ordinal);
            using var doc = System.Text.Json.JsonDocument.Parse(File.ReadAllBytes(path));
            foreach (var p in doc.RootElement.EnumerateObject())
            {
                if (p.Value.ValueKind == System.Text.Json.JsonValueKind.String && !p.Name.Contains('')) found[p.Name] = p.Value.GetString()!;
                else if (p.Value.ValueKind == System.Text.Json.JsonValueKind.Object && p.Value.TryGetProperty("v", out var v) && v.ValueKind == System.Text.Json.JsonValueKind.String) found[p.Name] = v.GetString()!;
            }
            return found;
        }

        var keys = Read(keysPath).Keys.ToList();
        var answers = Read(answersPath);
        var derived = DerivedLines.Of(keys);
        var names = keys.Where(k => !derived.Decorated.ContainsKey(k) && GameGlossary.IsNameText(k)).ToList();
        var theirs = new Dictionary<string, (string Before, string Now, bool Kept)>(StringComparer.Ordinal);
        var all = File.ReadAllLines(rowsPath);
        for (int i = 0; i + 2 < all.Length; i++)
        {
            if (all[i].StartsWith("  ", StringComparison.Ordinal) || !all[i + 1].StartsWith("  before: ", StringComparison.Ordinal)) continue;
            string now = all[i + 2].Substring("  now:    ".Length);
            theirs[all[i]] = (all[i + 1].Substring("  before: ".Length), now, now.EndsWith("  KEPT", StringComparison.Ordinal));
        }

        var syntax = TermDelimiters.Find(keys, Array.Empty<string>())?.Syntax ?? TermSyntax.None;
        var realign = new NameRealign(keys, answers, syntax);
        var result = realign.Run(names, derived.IsDerived, "French", (name, note) =>
            theirs.TryGetValue(name, out var t) ? System.Text.RegularExpressions.Regex.Replace(t.Now, @"  \(\d+/\d+\)(  KEPT)?$", "") : null);
        string Counts(NameRealign.Row r) => $"{r.Before}  ({r.HeldBefore}/{r.Citing})";
        int sameCounts = result.Rows.Count(r => theirs.TryGetValue(r.Name, out var t) && t.Before == Counts(r));
        int sameKept = result.Rows.Count(r => theirs.TryGetValue(r.Name, out var t) && t.Kept == r.Kept);
        Console.WriteLine($"NAMES   asked by us {result.Rows.Count}, rows of the prototype {theirs.Count}, both {result.Rows.Count(r => theirs.ContainsKey(r.Name))}, same counts {sameCounts}, same verdict {sameKept}; kept by us {result.Rows.Count(r => r.Kept)}, KEPT by the prototype {theirs.Values.Count(t => t.Kept)}");
        foreach (var r in result.Rows.Where(r => !theirs.ContainsKey(r.Name)).Take(3)) Console.WriteLine("        only ours: " + r.Name + " | " + Counts(r));
        foreach (var k in theirs.Keys.Where(k => result.Rows.All(r => r.Name != k)).Take(3)) Console.WriteLine("        only theirs: " + k + " | " + theirs[k].Before);
        foreach (var r in result.Rows.Where(r => theirs.TryGetValue(r.Name, out var t) && t.Before != Counts(r)).Take(3)) Console.WriteLine("        other counts: " + r.Name + " | ours " + Counts(r) + " | theirs " + theirs[r.Name].Before);
        return 0;
    }

    // --delimiters <keys file> [tokens.json]: the pair of signs the game writes its terms between, found on its own texts (files only), and the terms the prototype's asterisks would have taken.
    private static int Delimiters(string keysPath, string? tokensPath)
    {
        using var doc = System.Text.Json.JsonDocument.Parse(File.ReadAllBytes(keysPath));
        var keys = doc.RootElement.EnumerateObject().Where(p => !p.Name.StartsWith("_", StringComparison.Ordinal) || p.Value.ValueKind != System.Text.Json.JsonValueKind.Array).Select(p => p.Name).ToList();
        var tokens = tokensPath is not null && File.Exists(tokensPath)
            ? System.Text.Json.JsonSerializer.Deserialize<List<string>>(File.ReadAllBytes(tokensPath))!
            : new List<string>();
        var found = TermDelimiters.Find(keys, tokens);
        var star = TermSyntax.Between('*', '*');
        var starTerms = keys.SelectMany(k => star.TermsOf(k)).Select(t => t.ToLowerInvariant()).Distinct().Count();
        var terms = found is null ? 0 : keys.SelectMany(k => found.Syntax.TermsOf(k)).Select(t => t.ToLowerInvariant()).Distinct().Count();
        Console.WriteLine($"DELIM   {(found is null ? "none" : $"{found.Open}…{found.Close}: {found.Alone} of {found.Wrapped} wrapped texts also written alone")}; terms by this pair {terms}; terms the asterisks of the prototype took {starTerms}");
        return 0;
    }

    // --code-peak <literals|facts>: what reading the game's CODE alone takes — the process's own peak working set once it is read (one reading per process, so the peak is that reading's).
    private static int CodePeak(string game, string data, string what)
    {
        var sw = System.Diagnostics.Stopwatch.StartNew();
        var reader = CodeReaders.For(game, data);
        if (reader is null) { Console.WriteLine("CODEPEAK no reader"); return 1; }
        string said = what == "facts" ? $"{reader.Facts().Facts.Calls.Count} calls" : $"{reader.Literals().Literals.Count} uses";
        long peak = System.Diagnostics.Process.GetCurrentProcess().PeakWorkingSet64 / 1048576;
        long baseline = 0;
        foreach (var f in Directory.EnumerateFiles(game, "GameAssembly.dll", SearchOption.TopDirectoryOnly)) baseline += new FileInfo(f).Length;
        foreach (var f in Directory.EnumerateFiles(data, "global-metadata.dat", SearchOption.AllDirectories)) baseline += new FileInfo(f).Length;
        Console.WriteLine($"CODEPEAK {what}: {said} in {sw.Elapsed.TotalSeconds:F1}s, peak {peak} MB for {baseline / 1048576} MB of binary and metadata ({(double)peak * 1048576 / Math.Max(1, baseline):F1} per byte)");
        return 0;
    }

    private static int Live(string data)
    {
        long Now() => GC.GetTotalMemory(true) / 1048576;
        Console.WriteLine($"LIVE    start {Now()} MB");
        long max = 0; int n = 0;
        DataFolderWalk.Run(data, 114, null, o => { }, (done, of) => { if (done % 100 == 0) max = Math.Max(max, Now()); });
        Console.WriteLine($"LIVE    walk of the MonoBehaviours with a visit that does nothing: highest {max} MB");
        var index = UnityGameTranslator.Manager.Core.GameFiles.ScriptIndex.Build(data);
        Console.WriteLine($"LIVE    script index ({index.Count} scripts) held: {Now()} MB");
        GC.KeepAlive(index);
        return 0;
    }
}

/// <summary>BANC: says when each phase of the chain was reached (what a phase's own table costs is in these figures: a profile, not a proof).</summary>
internal sealed class TimingSink : UnityGameTranslator.Manager.Core.Extraction.IPhaseSink
{
    private readonly System.Diagnostics.Stopwatch _clock;
    private double _last;
    public TimingSink(System.Diagnostics.Stopwatch clock) { _clock = clock; }
    public void Reached(UnityGameTranslator.Manager.Core.Extraction.PhaseReport report) { double now = _clock.Elapsed.TotalSeconds; Console.WriteLine($"PROFILE phase {report.Id}: reached at {now:F1}s, {now - _last:F1}s since the last"); _last = now; }
    public void Read(TimeSpan took, int sources, IReadOnlyList<string> notRead) { _last = _clock.Elapsed.TotalSeconds; Console.WriteLine($"PROFILE reading the game: {took.TotalSeconds:F1}s, {sources} sources, ends at {_last:F1}s"); }
}
