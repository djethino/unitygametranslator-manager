namespace UnityGameTranslator.Manager.Core.Extraction;

/// <summary>A step reading its answers from the one door a real pass asks through (<see cref="PassAsker"/>): a question already answered is read from the ledger, any other is asked.</summary>
public sealed class AskedAnswers : IAnswers<string>
{
    private readonly PassAsker _asker;

    public AskedAnswers(PassAsker asker) { _asker = asker; }

    public string Get(string question) => _asker.Ask(question);
}

/// <summary>A yes/no question asked through the same door: the model's reply is read, and a reply that is neither is no answer (never taken for a no).</summary>
public sealed class AskedFlags : IAnswers<bool>
{
    private readonly PassAsker _asker;

    public AskedFlags(PassAsker asker) { _asker = asker; }

    public bool Get(string question)
    {
        string reply = _asker.Ask(question);
        return YesNo.Of(reply) switch
        {
            ShapingAnswer.Yes => true,
            ShapingAnswer.No => false,
            _ => throw new QuestionNotRecorded(question, "the model's reply", null, 0, "the reply is neither yes nor no: " + reply, final: true),
        };
    }
}

/// <summary>
/// The routing question's several draws, asked through the same door. The ledger holds ONE answer per question text, so each draw is a
/// question of its own — the text, a mark, the number of the draw. Two draws are asked; a third only when the first two differ (what
/// <see cref="RoutingAnswer.Of"/> reads), so a question the model answers the same twice costs two requests.
/// </summary>
public sealed class AskedRoutes : IAnswers<IReadOnlyList<string>>
{
    /// <summary>What separates a question from the number of its draw: a line end and a control character no question holds.</summary>
    public static readonly string DrawMark = "\n" + (char)0x1F + "draw ";

    private readonly PassAsker _asker;

    public AskedRoutes(PassAsker asker) { _asker = asker; }

    public static string Draw(string question, int number) => question + DrawMark + number;

    /// <summary>What a model reads of a question as the ledger holds it: the question alone, never the number of its draw (one more line under the texts shown changes the answer).</summary>
    public static string Sent(string asked) => IsDraw(asked, out var question, out _) ? question : asked;

    /// <summary>Splits a question as the ledger holds it into the question and the number of its draw; false when it is no draw.</summary>
    public static bool IsDraw(string asked, out string question, out int number)
    {
        int at = asked.LastIndexOf(DrawMark, StringComparison.Ordinal);
        question = asked;
        number = 0;
        if (at < 0 || !int.TryParse(asked.AsSpan(at + DrawMark.Length), System.Globalization.CultureInfo.InvariantCulture, out number)) return false;
        question = asked.Substring(0, at);
        return true;
    }

    /// <summary>The words the draws said (<see cref="RoutingAnswer.WordOf"/>); a reply that is none of the three is no answer, never taken for one.</summary>
    public IReadOnlyList<string> Get(string question)
    {
        string Word(int draw)
        {
            string reply = _asker.Ask(Draw(question, draw));
            return RoutingAnswer.WordOf(reply) ?? throw new QuestionNotRecorded(question, "the model's reply", null, 0, "the reply is neither all, some nor none: " + reply, final: true);
        }

        var answers = new List<string> { Word(1), Word(2) };
        if (answers[0] != answers[1]) answers.Add(Word(3));
        return answers;
    }
}

/// <summary>
/// The lexicon question asked through the same door: does a word's pair of translations name ONE thing of the game? Three draws at most, the majority of yes kept — as the prototype
/// keeps it — but a third is asked only when the first two differ (two alike ARE the majority of three), so a question the model answers the same twice costs two requests.
/// Each draw is a question of its own for the ledger (<see cref="AskedRoutes.Draw"/>). A reply that is neither yes nor no is no answer, never taken for a no.
/// </summary>
public sealed class AskedLexicon : IAnswers<bool>
{
    private readonly PassAsker _asker;

    public AskedLexicon(PassAsker asker) { _asker = asker; }

    public bool Get(string question)
    {
        int yes = 0, no = 0;
        for (int draw = 1; draw <= 3 && yes < 2 && no < 2; draw++)
        {
            string reply = _asker.Ask(AskedRoutes.Draw(question, draw));
            switch (YesNo.Of(reply))
            {
                case ShapingAnswer.Yes: yes++; break;
                case ShapingAnswer.No: no++; break;
                default: throw new QuestionNotRecorded(question, "the model's reply", null, 0, "the reply is neither yes nor no: " + reply, final: true);
            }
        }

        return yes >= 2;
    }
}

/// <summary>
/// WHAT A MODEL STAND-IN ANSWERS FROM THE RECORD of the prototype, by the exact text of the question: the model of a pass that must not
/// reach a real one. A question the record does not hold is not answered, it raises <see cref="QuestionNotRecorded"/> (with the nearest
/// recorded one), and the pass says so at that step.
///
/// ⚠ What it can NOT stand for: the translation and the glossary are kept only as their FINAL answer per key (after the prototype's
/// passes of capitals, final marks and lexicon), so the question here is the key, not the real prompt, and the passes after the first
/// are never exercised.
/// </summary>
public sealed class PrototypeModel
{
    /// <summary>The model name its answers are written under in a ledger: no server lists it, and a real pass names its own.</summary>
    public const string Name = "prototype-record";

    /// <summary>The fingerprint of « instruction » its answers are written under: the record has no instruction, so a real pass's (<see cref="QuestionLedger.RuleOf"/>) never equals it.</summary>
    public const string Rule = "prototype";

    private readonly RecordedAnswers<IReadOnlyList<string>> _routing;
    private readonly RecordedAnswers<string> _selection, _shaping, _holes;
    private readonly RecordedAnswers<IReadOnlyList<string>>? _lexicon;
    private readonly Dictionary<string, string> _lines, _glossary, _answers;
    private readonly Dictionary<string, string?> _wholes;
    private readonly string _folder;
    private readonly bool _byQuestion;
    private int _answers2;

    /// <summary>
    /// A recorded reply as a server writes it: the same value, the spacing and the line ends varying from one answer to the next, in the shapes a real server was seen to write
    /// (<see cref="ReplyShapes"/>). What reads a reply reads the VALUE; a bench that always wrote the same bytes could not tell a reader that compares bytes.
    /// </summary>
    internal string Spaced(string reply) => ReplyShapes.Of(reply, _answers2++);

    /// <param name="byQuestion">Answers the translation and the glossary by the question the main pass asks (a text and its note), from the prototype's `answers.json`; else by the text alone, from the file's final lines.</param>
    public PrototypeModel(PrototypeRecord record, bool byQuestion = false)
    {
        _byQuestion = byQuestion;
        _answers = byQuestion ? LfNotes(RecordedAnswers.ReadGlossary(record.Answers)) : new Dictionary<string, string>();
        _wholes = File.Exists(record.Wholes) ? System.Text.Json.JsonSerializer.Deserialize<Dictionary<string, string?>>(File.ReadAllBytes(record.Wholes))! : new Dictionary<string, string?>();
        _folder = record.Folder;
        _routing = RecordedAnswers.ReadAnswers(record.Routing);
        _selection = RecordedAnswers.ReadReplies(record.Selection);
        _shaping = RecordedAnswers.ReadReplies(record.Shaping);
        _holes = RecordedAnswers.ReadReplies(record.Holes);
        _lexicon = File.Exists(record.Lexicon) ? RecordedAnswers.ReadAnswers(record.Lexicon) : null;
        _lines = RecordedAnswers.ReadFinalLines(record.Translations);
        _glossary = File.Exists(record.Glossary) ? RecordedAnswers.ReadGlossary(record.Glossary) : new Dictionary<string, string>();
    }

    /// <summary>The answer to a question of a step ("routing", "selection", "shaping", "holes", "translation", "glossary").</summary>
    public string Answer(string step, string question)
    {
        switch (step)
        {
            case "routing":
                if (!AskedRoutes.IsDraw(question, out var asked, out int draw)) throw new InvalidOperationException("a routing question is asked by draws");
                var recorded = _routing.Get(asked);
                // what a model sends is the object its schema asks for, not the bare word the prototype recorded
                if (draw - 1 < recorded.Count) return Spaced("{\"answer\":\"" + recorded[draw - 1] + "\"}");
                throw new QuestionNotRecorded(question, "the draws recorded for it", null, 0, $"it holds {recorded.Count} answers, draw {draw} was asked");
            case "selection": return Spaced(_selection.Get(question));
            case "shaping":
            case "shaping-transforms": return Spaced(_shaping.Get(question));
            case "holes": return Spaced(_holes.Get(question));
            case "lexicon":
                if (!AskedRoutes.IsDraw(question, out var pair, out int pairDraw)) throw new InvalidOperationException("a lexicon question is asked by draws");
                if (_lexicon is null) throw new QuestionNotRecorded(question, "the lexicon's answers", null, 0, "the record holds none");
                var drawn = _lexicon.Get(pair);
                if (pairDraw - 1 < drawn.Count) return Spaced("{\"answer\":\"" + drawn[pairDraw - 1] + "\"}");
                throw new QuestionNotRecorded(question, "the draws recorded for it", null, 0, $"it holds {drawn.Count} answers, draw {pairDraw} was asked");
            case "wholes": return Whole(question);
            case "translation": return _byQuestion ? Keyed(_answers, question, "translations-cold.json.answers.json") : Keyed(_lines, question, "translations-cold.json");
            case "glossary": return _byQuestion ? Keyed(_answers, question, "translations-cold.json.answers.json") : Keyed(_glossary, question, "the glossary kept beside it");
            default: throw new ArgumentException("no such step: " + step);
        }
    }

    /// <summary>
    /// The note of a recorded question with the line ends of the Manager (LF): the prototype wrote the note of a template's frame with those of the machine it ran on (CRLF under Windows), and the
    /// Manager writes the same note on every machine.
    /// </summary>
    private static Dictionary<string, string> LfNotes(Dictionary<string, string> recorded)
    {
        var kept = new Dictionary<string, string>(recorded.Count, StringComparer.Ordinal);
        foreach (var (question, reply) in recorded)
        {
            int at = question.IndexOf(LineQuestion.NoteMark);
            kept[at < 0 ? question : question.Substring(0, at + 1) + question.Substring(at + 1).Replace("\r\n", "\n", StringComparison.Ordinal)] = reply;
        }

        return kept;
    }

    /// <summary>
    /// What the prototype recorded for a glued name's question. It kept the answers by the name the game shows, and by what keeps two questions about one name apart (a template holding a word of the
    /// game itself, a name made of repeated entries): the key is read back from the question.
    /// </summary>
    private string Whole(string question)
    {
        var (system, user) = WholeQuestion.Split(question);
        var shown = System.Text.RegularExpressions.Regex.Match(user, "^The game shows this name as \"(.*)\"\\. Write ", System.Text.RegularExpressions.RegexOptions.Singleline);
        if (!shown.Success) throw new QuestionNotRecorded(question, "the record of the whole names", null, 0, "the question does not say the name the game shows");
        string key = shown.Groups[1].Value
                     + (system.StartsWith("You write the names of characters for a video game", StringComparison.Ordinal) ? "\u0001name-no-pieces"
                         : user.Contains("(a word of the game itself: translate it as the name needs)", StringComparison.Ordinal) ? "\u0001fixed-word" : "");
        return _wholes.TryGetValue(key, out var written) ? written ?? "" : throw new QuestionNotRecorded(question, "the record of the whole names", null, 0, "none under " + key);
    }

    private static string Keyed(Dictionary<string, string> held, string key, string source) =>
        held.TryGetValue(key, out var word) ? word : throw new QuestionNotRecorded(key, source, null, 0, "");
}

/// <summary>The door the main pass asks through (see <see cref="MainPass.Run"/>).</summary>
/// <param name="AskWhole">A glued name's two messages (system, user) to the reply that writes it, or null when nobody could answer (<see cref="WholeQuestion"/>); null: the templates are not induced.</param>
public sealed record MainPassSource(Func<string, string?> Earlier, Func<string, string?, string?> AskLine, Func<string, string?, string?> AskTerm, Func<string, string, string?> AskAgain, Func<string, bool?>? OneThing = null,
                                    Func<string, string, string?>? AskWhole = null);

/// <summary>
/// WHERE EACH STEP OF THE COLD CHAIN GETS ITS ANSWERS: the record of the prototype (<see cref="Recorded"/>) or the one door a real pass
/// asks through (<see cref="Asked"/>) — the chain reads the same members either way.
///
/// 🔴 A question nobody can answer (<see cref="QuestionNotRecorded"/>) leaves the unit, the line or the term without its answer and is
/// COUNTED (<see cref="Unanswered"/>); nothing stands in for it.
/// </summary>
public sealed class ColdChainAnswers
{
    private readonly Dictionary<string, PassAsker> _askers = new(StringComparer.Ordinal);
    private readonly Dictionary<string, int> _unanswered = new(StringComparer.Ordinal);
    private readonly List<LeftQuestion> _left = new();

    /// <summary>The windows' answers, the merge's and the code assemblies' — null when the families are read from a record's file instead.</summary>
    public IAnswers<string>? Windows { get; private init; }
    public IAnswers<string>? WindowMerge { get; private init; }
    public IAnswers<bool>? CodeHolds { get; private init; }

    /// <summary>Told the game's tokens as soon as the chain has found them.</summary>
    public Action<IReadOnlyList<string>>? TokensFound { get; private init; }

    /// <summary>Told how the game writes its terms once the chain has measured it, before any text is asked.</summary>
    public Action<TermSyntax>? SyntaxFound { get; private init; }

    /// <summary>Where the main pass of the translation asks, when it is run as a pass (<see cref="MainPass"/>); null when the translation is read from the record's final lines.</summary>
    public MainPassSource? Main { get; private init; }

    public IAnswers<IReadOnlyList<string>> Routing { get; private init; } = null!;
    public IAnswers<string> Selection { get; private init; } = null!;
    public IAnswers<string> Shaping { get; private init; } = null!;

    /// <summary>The answers to the transformations question; null when the same source answers it (a record keeps both together).</summary>
    public IAnswers<string>? ShapingTransforms { get; private init; }
    public IAnswers<string> Holes { get; private init; } = null!;

    /// <summary>The translation of a text (its key), or null when there is none yet.</summary>
    public Func<string, string?> Translation { get; private init; } = null!;

    /// <summary>The word of a term (in lower case), or null when there is none yet.</summary>
    public Func<string, string?> Glossary { get; private init; } = null!;

    /// <summary>The glossary as a record keeps it, when it does: a pass has no such list.</summary>
    public IReadOnlyDictionary<string, string>? GlossaryKept { get; private init; }

    /// <summary>The questions each step asked of the model and read from the ledger, in the order the steps first asked; empty for a record.</summary>
    public IReadOnlyList<(string Step, int Asked, int Reused, int Unanswered)> Counts() =>
        _askers.Select(p => (p.Key, p.Value.Asked, p.Value.Reused, _unanswered.GetValueOrDefault(p.Key))).ToList();

    /// <summary>The questions of a step the SERVER gave no answer to (<see cref="QuestionNotRecorded.Final"/> false): asked again when the pass goes on. A question the model could not answer is not one of them: it is in <see cref="Left"/>.</summary>
    public int Unanswered(string step) => _left.Count(l => l.Step == step && !l.Final);

    /// <summary>Every question this run left without an answer, in the order met: the model's (final) and the server's.</summary>
    public IReadOnlyList<LeftQuestion> Left => _left;

    /// <summary>The chain as it has always run: every answer read from the record's files.</summary>
    public static ColdChainAnswers Recorded(PrototypeRecord record)
    {
        var lines = RecordedAnswers.ReadFinalLines(record.Translations);
        var kept = File.Exists(record.Glossary) ? RecordedAnswers.ReadGlossary(record.Glossary) : new Dictionary<string, string>();
        return new ColdChainAnswers
        {
            Routing = RecordedAnswers.ReadAnswers(record.Routing),
            Selection = RecordedAnswers.ReadReplies(record.Selection),
            Shaping = RecordedAnswers.ReadReplies(record.Shaping),
            Holes = RecordedAnswers.ReadReplies(record.Holes),
            Translation = key => lines.TryGetValue(key, out var v) ? v : null,
            Glossary = id => kept.TryGetValue(id, out var v) ? v : null,
            GlossaryKept = kept,
        };
    }

    /// <summary>
    /// The chain as a pass runs it: every question goes through the <see cref="PassAsker"/> of its step (the ledger first, then the guard, then
    /// the model).
    /// </summary>
    /// <param name="asker">Gives the asker of a step (<see cref="PassSteps.All"/>) once; the pass keeps it.</param>
    /// <param name="askFamilies">Whether the families are asked too; false reads them from the record's file (a bench that has no model for them).</param>
    /// <param name="mainPass">Whether the translation is asked as the prototype's main pass does (the terms, then each text with its notes, the derived ones following) rather than read as final lines.</param>
    /// <param name="tokensFound">Told the game's tokens once the chain has found them, before any text is asked (a real model's door protects them as slots).</param>
    /// <param name="progress">Told each question as it is done (asked or read from the ledger): how the screen says question N of M.</param>
    public static ColdChainAnswers Asked(Func<string, PassAsker> asker, bool askFamilies = true, bool mainPass = false, Action<IReadOnlyList<string>>? tokensFound = null, Action<TermSyntax>? syntaxFound = null, PassProgress? progress = null)
    {
        var self = new ColdChainAnswers();
        PassAsker Of(string step)
        {
            if (!self._askers.TryGetValue(step, out var a)) self._askers[step] = a = asker(step);
            return a;
        }

        string? Word(string step, string question)
        {
            try { return Of(step).Ask(question); }
            catch (QuestionNotRecorded left) when (self.CountUnanswered(step, left)) { return null; }
        }

        MainPassSource? main = null;
        if (mainPass)
            main = new MainPassSource(
                line => Of("translation").Peek(line),
                (line, note) => { try { return Word("translation", LineQuestion.Key(line, note)); } finally { progress?.Tick(); } },
                // a term kept from an earlier pass is not asked again, whatever its note said then: the note carries the names' earlier translations, which change
                (term, note) => Of("glossary").PeekWhere(k => LineQuestion.Split(k).Line == term) ?? Word("glossary", LineQuestion.Key(term, note)),
                // a text asked again by a check: counted on step 6's line
                (name, line) => { try { return Word("translation", LineQuestion.RepassKey(name, line)); } finally { progress?.Tick(); } },
                // the lexicon: whether a pair of translations names one thing, null when nobody could say
                question =>
                {
                    try { return new AskedLexicon(Of("lexicon")).Get(question); }
                    catch (QuestionNotRecorded left) when (self.CountUnanswered("lexicon", left)) { return null; }
                    finally { progress?.Tick(); }
                },
                // a glued name: the two messages of its question, kept in the ledger as one text
                (system, user) => Word("wholes", WholeQuestion.Key(system, user)));

        return new ColdChainAnswers(self)
        {
            Main = main,
            TokensFound = tokensFound,
            SyntaxFound = syntaxFound,
            Windows = askFamilies ? new CountedAnswers<string>(new AskedAnswers(Of("hypotheses")), progress) : null,
            WindowMerge = askFamilies ? new AskedAnswers(Of("hypotheses-merge")) : null,
            CodeHolds = askFamilies ? new CountedAnswers<bool>(new AskedFlags(Of("hypotheses-code")), progress) : null,
            Routing = new CountedAnswers<IReadOnlyList<string>>(new AskedRoutes(Of("routing")), progress),
            // the selection counts containers, not places: its count begins again when its first question is asked
            Selection = new CountedAnswers<string>(new AskedAnswers(Of("selection")), progress, () => progress?.Unit("container")),
            Shaping = new CountedAnswers<string>(new AskedAnswers(Of("shaping")), progress),
            ShapingTransforms = new AskedAnswers(Of("shaping-transforms")),
            Holes = new CountedAnswers<string>(new AskedAnswers(Of("holes")), progress),
            Translation = key => Word("translation", key),
            Glossary = id => Word("glossary", id),
        };
    }

    /// <summary>Counts a question nobody could answer — the count IS how it is said (<see cref="Counts"/>), one per question — keeps what it was about and why, and says the case is recognised.</summary>
    private bool CountUnanswered(string step, QuestionNotRecorded left)
    {
        _unanswered[step] = _unanswered.GetValueOrDefault(step) + 1;
        _left.Add(LeftQuestion.Of(step, left));
        return true;
    }

    private ColdChainAnswers() { }

    /// <summary>A bundle that shares the counters of the one that builds it, so the asked ones are counted where the pass reads them.</summary>
    private ColdChainAnswers(ColdChainAnswers counters)
    {
        _askers = counters._askers;
        _unanswered = counters._unanswered;
        _left = counters._left;
    }
}
