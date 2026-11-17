using UnityGameTranslator.Manager.Core.Extraction;

namespace UnityGameTranslator.Manager.Core.Checks;

/// <summary>A term or a name the game writes without asterisks: which a text writes, what its answer lacks, and when the line asked again with the glossary is kept. Every text here is invented.</summary>
internal static class BareTermsChecks
{
    private static BareTerms Make(IReadOnlyList<string> keys, IReadOnlyDictionary<string, string> answers, IReadOnlyDictionary<string, string>? terms = null, IReadOnlySet<string>? nameWords = null,
                                  IEnumerable<string>? spellings = null, IReadOnlyDictionary<string, string>? nameAnswers = null)
    {
        var wholeNames = keys.Where(GameGlossary.IsNameText).ToList();
        terms ??= new Dictionary<string, string> { ["overclock"] = "Surcadence" };
        return new BareTerms(keys, wholeNames, terms, nameWords ?? new HashSet<string>(), spellings ?? new[] { "Overclock" }, answers, nameAnswers ?? new Dictionary<string, string>(), new NameRealign(keys, answers), TestSyntax.Star);
    }

    /// <summary>A text is read only for the spellings it may hold (told by their first characters): every one it holds is still found, wherever it stands and whatever it touches.</summary>
    public static void FoundWhereverItStands()
    {
        Program.Section("Bare terms: found wherever they stand, whatever they touch");

        var keys = new[] { "Star Coins", "Keep the Star Coins", "(Star Coins)" };
        var answers = keys.ToDictionary(k => k, k => k, StringComparer.Ordinal);
        var bare = Make(keys, answers, new Dictionary<string, string> { ["overclock"] = "Surcadence", ["core"] = "noyau", ["starcore"] = "cœur" }, spellings: new[] { "Overclock", "Core", "X", "StarCore" });
        Program.Check(bare.Of("Raise the Overclock").SequenceEqual(new[] { "Overclock" }) && bare.Of("你好 raise Overclock 吗").SequenceEqual(new[] { "Overclock" }) && bare.Of("the (Overclock)").SequenceEqual(new[] { "Overclock" })
                      && bare.Of("level 3 and Overclock!").Count == 1 && bare.Of("你好，the Core。").SequenceEqual(new[] { "Core" }) && bare.Of("Pick Overclock and Core").SequenceEqual(new[] { "Overclock", "Core" })
                      && bare.Of("the 3Overclock").Count == 1 && bare.Of("你好Overclock").Count == 0 && bare.Of("StarCore online").SequenceEqual(new[] { "StarCore" }),
            "a term is found beside a sign or among characters of another script, in the order the spellings are read; glued to a digit it is found, glued to a letter it is no word of its own", string.Join(" ; ", new[] { "Raise the Overclock", "你好 raise Overclock 吗", "the (Overclock)", "level 3 and Overclock!", "你好，the Core。", "Pick Overclock and Core", "the 3Overclock", "你好Overclock" }.Select(t => t + " => " + string.Join("|", bare.Of(t)))));
        Program.Check(bare.Of("Raise the Star Coins").Count == 0 && bare.Of("Nothing here").Count == 0, "a text that holds none of the spellings finds none", "");
    }

    public static void Reading()
    {
        Program.Section("Bare terms: what a text writes without asterisks, and the line asked again with the glossary");

        var none = new Dictionary<string, string>();
        var bare = Make(Array.Empty<string>(), none);
        Program.Check(bare.Of("Raise the Overclock level").SequenceEqual(new[] { "Overclock" }) && bare.Of("Raise the Overclock and the Overclock").Count == 1,
            "a term written with its capital away from the start of a sentence is read bare, once", string.Join("|", bare.Of("Raise the Overclock level")));
        Program.Check(bare.Of("Raise the overclock level").Count == 0 && bare.Of("Overclock the machine").Count == 0 && bare.Of("Done. Overclock the machine").Count == 0 && bare.Of("Raise the Overclocking level").Count == 0,
            "a term in small letters, or its capital the position asks for, or inside a longer word, is not", "");
        Program.Check(bare.Of("Gain *Overclock* now").Count == 0 && bare.Of("Gain [!v*0] Overclock now").Count == 1 && bare.Of("Gain <b>Overclock</b> now").Count == 1 && bare.Of("RAISE THE OVERCLOCK").Count == 0,
            "a term between asterisks is the glossary's own; slots and tags are stepped over; a text all in capitals has no capital to read", "");
        Program.Check(bare.Missing("Raise the Overclock level", "Augmentez le niveau de Surcadence").Count == 0 && bare.Missing("Raise the Overclock level", "Augmentez le niveau de surcharge").SequenceEqual(new[] { "Overclock" })
                      && bare.Missing("Raise the Overclock level", null).Count == 0,
            "an answer lacks a term when it does not hold its word, in any form; no answer lacks nothing", "");
        Program.Check(bare.Note(new[] { "Overclock" }, "French") == "In this text the game writes some of its terms without asterisks: Overclock is *Surcadence*. Where one of these words names that term of the game, use its name, without asterisks; an adjective or a verb among them still agrees with this sentence (gender, number, person, mood), and the name takes the number this sentence gives it, as French grammar requires. Where it is an ordinary word, translate it as usual.",
            "the note names each word and its glossary word and leaves ordinary words alone", bare.Note(new[] { "Overclock" }, "French"));

        // a longer term met first holds its place
        var two = new BareTerms(Array.Empty<string>(), Array.Empty<string>(), new Dictionary<string, string> { ["attack unit"] = "Unité d'attaque", ["attack units"] = "Unités d'attaque" }, new HashSet<string>(),
            new[] { "Attack Unit", "Attack Units" }, none, none, new NameRealign(Array.Empty<string>(), none), TestSyntax.Star);
        Program.Check(two.Of("Send Attack Units and one Attack Unit").SequenceEqual(new[] { "Attack Units", "Attack Unit" }), "a longer term met first holds the place, so its shorter form is not read in it", string.Join("|", two.Of("Send Attack Units and one Attack Unit")));

        // a whole name of the file: read in sentences, when its translation is the established one
        var keys = new List<string> { "Sync Core", "Use the Sync Core now", "Break the Sync Core", "The Sync Core hums", "Open a Sync Core here", "Hold the Sync Core" };
        var answers = new Dictionary<string, string>
        {
            ["Sync Core"] = "Noyau de synchro", ["Use the Sync Core now"] = "Utilisez le noyau de synchro", ["Break the Sync Core"] = "Cassez le noyau de synchro",
            ["The Sync Core hums"] = "Le noyau de synchro vibre", ["Open a Sync Core here"] = "Ouvrez un cœur ici", ["Hold the Sync Core"] = "Tenez le cœur",
        };
        var named = Make(keys, answers, new Dictionary<string, string>(), null, Array.Empty<string>());
        Program.Check(named.IsEstablished("Sync Core") && named.Of("Use the Sync Core now").SequenceEqual(new[] { "Sync Core" }) && named.Of("Sync Core").Count == 0
                      && named.Missing("Open a Sync Core here", answers["Open a Sync Core here"]).SequenceEqual(new[] { "Sync Core" }),
            "a name whose translation more than half of its citing lines hold is read bare in a sentence, never in a name's own line", string.Join("|", named.Of("Use the Sync Core now")));
        var odd = new Dictionary<string, string>(answers) { ["Sync Core"] = "Cœur synchronisé" };
        var oddNamed = Make(keys, odd, new Dictionary<string, string>(), null, Array.Empty<string>());
        var realigned = Make(keys, odd, new Dictionary<string, string>(), null, Array.Empty<string>(), new Dictionary<string, string> { ["Sync Core"] = "noyau de synchro" });
        Program.Check(!oddNamed.IsEstablished("Sync Core") && oddNamed.Of("Use the Sync Core now").Count == 0 && realigned.NameAnswer("Sync Core") == "noyau de synchro" && realigned.TermWord("Sync Core") == "noyau de synchro",
            "a name that is the odd one is not pushed into sentences; a name asked again is read as it was kept", "");

        // …and its last word instead, when it is an established word of names the name holds
        var heads = new List<string> { "Copy Core", "Sync Core", "Use the Copy Core", "Use the Sync Core", "Break the Copy Core now", "Break the Sync Core now" };
        var headAnswers = new Dictionary<string, string>
        {
            ["Copy Core"] = "Cœur copié", ["Sync Core"] = "Cœur synchro", ["Use the Copy Core"] = "Utilisez le noyau copié", ["Use the Sync Core"] = "Utilisez le noyau synchro",
            ["Break the Copy Core now"] = "Cassez le noyau copié", ["Break the Sync Core now"] = "Cassez le noyau synchro",
        };
        var withHead = Make(heads, headAnswers, new Dictionary<string, string> { ["core"] = "noyau" }, new HashSet<string> { "core" }, new[] { "Core" });
        Program.Check(!withHead.IsEstablished("Copy Core") && withHead.IsEstablishedHead("core") && withHead.Of("Take care of the Copy Core").Count == 0 && withHead.Of("Core").Count == 0
                      && withHead.Of("The Sync Core").SequenceEqual(new[] { "Core" }) && withHead.Of("Pick a Copy Core").Count == 0,
            "a name not established is not read; a word of names is read in names only, where it ends them", string.Join("|", withHead.Of("Pick a Copy Core")));
    }

    public static void HeadOfAName()
    {
        Program.Section("Bare terms: the last word of a name that is not established");

        // `Copy Core` is the odd one of its sentences (« cœur »), but the sentences of the names ending with `Core` write « noyau »: its own translation holds that word, so the head is read in its place
        var keys = new List<string> { "Copy Core", "Sync Core", "Use the Copy Core", "Break the Copy Core now", "Use the Sync Core", "Break the Sync Core now", "Hold the Sync Core", "Drop the Sync Core now" };
        var answers = new Dictionary<string, string>
        {
            ["Copy Core"] = "Noyau copié", ["Sync Core"] = "Noyau synchro",
            ["Use the Copy Core"] = "Utilisez le cœur copié", ["Break the Copy Core now"] = "Cassez le cœur copié",
            ["Use the Sync Core"] = "Utilisez le noyau synchro", ["Break the Sync Core now"] = "Cassez le noyau synchro", ["Hold the Sync Core"] = "Tenez le noyau synchro", ["Drop the Sync Core now"] = "Lâchez le noyau synchro",
        };
        var wholeNames = keys.Where(GameGlossary.IsNameText).ToList();
        var bare = new BareTerms(keys, wholeNames, new Dictionary<string, string> { ["core"] = "noyau" }, new HashSet<string> { "core" }, new[] { "Core" }, answers, new Dictionary<string, string>(), new NameRealign(keys, answers), TestSyntax.Star);
        Program.Check(bare.IsEstablished("Sync Core") && !bare.IsEstablished("Copy Core") && bare.IsEstablishedHead("core"), "the name its sentences write is established, the odd one is not, and the word of names its sentences write is an established head",
            $"{bare.IsEstablished("Sync Core")} {bare.IsEstablished("Copy Core")} {bare.IsEstablishedHead("core")}");
        Program.Check(bare.Of("Take a Copy Core home").SequenceEqual(new[] { "Core" }) && bare.Of("Take a Sync Core home").SequenceEqual(new[] { "Sync Core" }),
            "a name that is not established gives its last word instead; an established one is read whole", string.Join("|", bare.Of("Take a Copy Core home")) + " / " + string.Join("|", bare.Of("Take a Sync Core home")));
    }

    public static void Boundaries()
    {
        Program.Section("Bare terms: exactly half is not more than half");

        // a name held by two of four citing lines is not established: « more than half », not half
        var keys = new List<string> { "Sync Core", "Use the Sync Core", "Break the Sync Core now", "Hold the Sync Core", "Drop the Sync Core now" };
        var answers = new Dictionary<string, string>
        {
            ["Sync Core"] = "Noyau synchro", ["Use the Sync Core"] = "Utilisez le noyau synchro", ["Break the Sync Core now"] = "Cassez le noyau synchro", ["Hold the Sync Core"] = "Tenez le cœur", ["Drop the Sync Core now"] = "Lâchez le cœur",
        };
        var half = new BareTerms(keys, keys.Where(GameGlossary.IsNameText).ToList(), new Dictionary<string, string>(), new HashSet<string>(), Array.Empty<string>(), answers, new Dictionary<string, string>(), new NameRealign(keys, answers), TestSyntax.Star);
        Program.Check(!half.IsEstablished("Sync Core") && half.Of("Take a Sync Core home").Count == 0, "a name held by exactly half of the lines citing it is not established", "");

        // and the same for a word of names: held by one sentence of two, it is not an established head, so a name not established does not give it
        var heads = new List<string> { "Copy Core", "Sync Core", "Use the Copy Core", "Break the Sync Core now" };
        var headAnswers = new Dictionary<string, string>
        {
            ["Copy Core"] = "Noyau copié", ["Sync Core"] = "Noyau synchro", ["Use the Copy Core"] = "Utilisez le noyau copié", ["Break the Sync Core now"] = "Cassez le cœur synchro",
        };
        var one = new BareTerms(heads, heads.Where(GameGlossary.IsNameText).ToList(), new Dictionary<string, string> { ["core"] = "noyau" }, new HashSet<string> { "core" }, new[] { "Core" }, headAnswers, new Dictionary<string, string>(), new NameRealign(heads, headAnswers), TestSyntax.Star);
        Program.Check(!one.IsEstablishedHead("core") && !one.IsEstablished("Sync Core") && one.Of("Take a Sync Core home").Count == 0, "a word of names held by exactly half of the sentences citing its names is not an established head", "");

        // a text all in capitals has no capital to read, even where its words are the spelling's
        var caps = new BareTerms(Array.Empty<string>(), Array.Empty<string>(), new Dictionary<string, string> { ["overclock"] = "Surcadence" }, new HashSet<string>(), new[] { "OVERCLOCK" }, new Dictionary<string, string>(), new Dictionary<string, string>(), new NameRealign(Array.Empty<string>(), new Dictionary<string, string>()), TestSyntax.Star);
        Program.Check(caps.Of("RAISE THE OVERCLOCK LEVEL").Count == 0 && caps.Of("Raise the OVERCLOCK level").Count == 1, "a text written all in capitals is never read bare; the same spelling in a text that also writes small letters is", "");
    }

    public static void Asking()
    {
        Program.Section("Bare terms: the line asked again, kept only when better");

        var none = new Dictionary<string, string>();
        var bare = new BareTerms(Array.Empty<string>(), Array.Empty<string>(), new Dictionary<string, string> { ["overclock"] = "Surcadence" }, new HashSet<string>(), new[] { "Overclock" }, none, none, new NameRealign(Array.Empty<string>(), none), TestSyntax.Star);
        string key = "Raise the Overclock level ([!v*0]) now.";
        string given = "Augmentez le niveau de surcharge ([!v*0]) maintenant.";
        var calls = new List<string>();
        string? Ask(string text, string note) { calls.Add(note); return "Augmentez le niveau de Surcadence ([!v*0]) maintenant."; }
        string? answer = BareRepass.Answer(bare, key, null, given, null, "French", Ask, out bool asked);
        Program.Check(asked && answer == "Augmentez le niveau de Surcadence ([!v*0]) maintenant." && calls.Count == 1 && calls[0].StartsWith("In this text the game writes some of its terms without asterisks:", StringComparison.Ordinal),
            "an answer lacking the term's word is asked again with the glossary, and the answer that holds it is kept", answer ?? "(none)");
        calls.Clear();
        string? withEntry = BareRepass.Answer(bare, key, "A note first.", given, null, "French", Ask, out _);
        Program.Check(calls[0].StartsWith("A note first.\nIn this text the game writes", StringComparison.Ordinal), "the note the line was first asked with stays, the glossary's follows", calls[0][..40]);

        // better only: the terms between asterisks as many, every word asked for named, the marks as they were, no more of the source copied
        string? Reply(string text) => text;
        string Kept(string again) => BareRepass.Answer(bare, key, null, given, null, "French", (t, n) => again, out _)!;
        Program.Check(Kept("Augmentez le niveau de Surcadence ([!v*0]): maintenant.") == given && Kept("Augmentez le niveau de surcharge ([!v*0]) maintenant.") == given && Kept("Augmentez le niveau de *Surcadence* ([!v*0]) maintenant.") == given,
            "an answer that changed the marks, still lacks the word, or adds a term between asterisks is no better: the given one stays", "");
        Program.Check(Kept("Raise Surcadence ([!v*0]) now.") == given, "an answer that copies more of the source's own words is no better", Kept("Raise Surcadence ([!v*0]) now."));
        Program.Check(BareRepass.Answer(bare, key, null, null, null, "French", Ask, out bool a1) is null && !a1 && BareRepass.Answer(bare, key, null, key, null, "French", Ask, out bool a2) == key && !a2
                      && BareRepass.Answer(bare, "Plain text", null, "Texte", null, "French", Ask, out bool a3) == "Texte" && !a3,
            "no answer, an answer that IS its source, or a text writing no term bare is left alone and asks nothing", "");
        calls.Clear();
        string? before = BareRepass.Answer(bare, key, null, given, "Augmentez le niveau de Surcadence ([!v*0]) maintenant.", "French", Ask, out bool a4);
        Program.Check(before == "Augmentez le niveau de Surcadence ([!v*0]) maintenant." && !a4 && calls.Count == 0, "an answer an earlier pass wrote that already holds every term with the same marks is kept, never asked again", "");

        // in the pass
        var keys = new[] { "Raise the Overclock level", "Plain text", "Raise the Overclock", "Same" };
        var lines = new Dictionary<string, string> { ["Raise the Overclock level"] = "Augmentez le niveau de surcharge", ["Plain text"] = "Texte", ["Raise the Overclock"] = "Augmentez la surcharge", ["Same"] = "Same" };
        var bare2 = new BareTerms(keys, Array.Empty<string>(), new Dictionary<string, string> { ["overclock"] = "Surcadence" }, new HashSet<string>(), new[] { "Overclock" }, lines, none, new NameRealign(keys, lines), TestSyntax.Star);
        var noted = new List<string>();
        var counts = BareRepass.Run(bare2, keys, k => k == "Raise the Overclock", k => k == "Same" ? "x" : null, _ => null, lines, "French", (t, n) => { noted.Add(t); return t == "Raise the Overclock level" ? "Augmentez le niveau de Surcadence" : null; });
        Program.Check(counts == new BareRepass.Counts(1, 1, 1) && lines["Raise the Overclock level"] == "Augmentez le niveau de Surcadence" && lines["Raise the Overclock"] == "Augmentez la surcharge" && noted.Count == 1,
            "in the pass, each asked text with a missing word is asked again, a derived text never, and the answers that are better replace the lines", counts.ToString());
    }
}
