using UnityGameTranslator.Common;

namespace UnityGameTranslator.Manager.Core.Extraction;

/// <summary>What the optimization was given: the translation file read, who it is for, what is chosen, and where its answers come from.</summary>
/// <param name="Ask">The one door the questions go through (the ledger, the guard, a model): <see cref="OptimizationRunner"/> builds it from the answers of a real pass; a check gives stand-ins.</param>
/// <param name="TranslateCaptured">Whether the keys captured with no translation are translated (the option the person ticked, kept beside the pass when it starts).</param>
/// <param name="Answers">The answers of a real pass: told the game's tokens and the signs of its terms, and the questions the server did not answer are read from it. Null when nothing is asked of a model.</param>
/// <param name="Phases">Told, at the end of each phase, what it took, what it gave and what it found.</param>
/// <param name="StopAfter">The phase to stop at the end of (<see cref="PhaseReachedStop"/>): how one phase is run alone. The phases before it are read again from the answers kept.</param>
public sealed record OptimizationChainInput(OptimizationInput File, string GameName, string? SteamId, string SourceLanguage, string TargetLanguage, OptimizationAsk Ask, bool TranslateCaptured,
                                            PassGuard? Guard = null, ColdChainAnswers? Answers = null, IPhaseSink? Phases = null, string? StopAfter = null, PassProgress? Progress = null);

/// <summary>What the optimization made.</summary>
/// <param name="Json">The file of the format 2 the pass leaves: the lines as they will be, the templates, the terms, the links.</param>
/// <param name="Retired">The keys of the machine's lines a template now reproduces word for word: they leave the game's file when the pass is applied (`retired.json`).</param>
/// <param name="ToRead">Everything a check, a term, a template or a link would change in a line a person stands behind (or a machine line a person linked): said, never written.</param>
/// <param name="Skipped">Lines the socle's rules refused to write, each with its reason.</param>
/// <param name="Validated">The validated lines (H, V) the pass brings in line with the rest of a person's work or retires, each with the words it read (`harmonized.json`, §18): Apply checks them before touching one.</param>
public sealed record OptimizationChainResult(string Json, IReadOnlyList<string> Retired, IReadOnlyList<ToReadLine> ToRead, IReadOnlyList<string> Steps, IReadOnlyList<ColdFileSkip> Skipped, int Lines, int Linked, int Rewritten, int Templates,
                                             IReadOnlyDictionary<string, string>? Validated = null);

/// <summary>
/// THE OPTIMIZATION, from a translation file to the file it leaves — the phases in the order the card shows them, this class only passing what each gives to the next: the file read, the terms (their word read from
/// the lines, or asked once), the keys captured with no translation (only when asked), the checks over the lines, the templates deduced from the lines (no question), the links last. Each phase ends with its record
/// (<see cref="IPhaseSink"/>), so a pass stopped anywhere is taken up again where it stopped: what was answered is in the ledger and is read back, what asks nothing is computed again.
///
/// 🔴 What it may write: a line the machine wrote may be rewritten, linked, or taken out when a template reproduces it word for word; a line a person stands behind (H with words, V, S) is NEVER written, never
/// taken out, and every time something would have changed it, it is said (<see cref="ToReadLine"/>) and nothing more. The file it makes is of the format 2.
/// </summary>
public static class OptimizationChain
{
    public static OptimizationChainResult Run(OptimizationChainInput input)
    {
        var guard = input.Guard;
        var file = input.File;
        var steps = new List<string>();
        guard?.Check("the start");

        string taken = Fingerprint.Of(file.Lines.Select(p => p.Key + "\u001F" + p.Value.Tag + "\u001F" + p.Value.Value));
        int leftMark = 0;
        void Reach(string id, string given, int count, string summary, Func<PhaseResult?> result, bool withLeft)
        {
            var left = withLeft && input.Answers is { } answers ? answers.Left.Skip(leftMark).ToList() : new List<LeftQuestion>();
            if (withLeft && input.Answers is { } a) leftMark = a.Left.Count;
            input.Phases?.Reached(new PhaseReport(id, taken, given, count, summary, input.Phases is null ? null : result(), left.Count(l => !l.Final), left));
            taken = given;
            if (input.StopAfter == id && id != SmartOperations.Optimization.Last.Id) throw new PhaseReachedStop(id, steps.ToList());
        }

        // 1. the file
        input.Progress?.Begin("reading", "line", file.Lines.Count);
        steps.Add($"file: format {file.Format}, {file.Lines.Count:N0} lines ({file.Given.Count:N0} by people, {file.Machine:N0} by the machine, {file.WithoutValue.Count:N0} with no translation), {file.Lists.Count:N0} lists");
        Reach("reading", taken, file.Lines.Count, steps[^1], () => new PhaseResult(new[] { "Kind", "Lines" }, new[]
        {
            (IReadOnlyList<string>)new[] { "written by a person", file.Given.Count.ToString("N0") }, new[] { "written by the machine", file.Machine.ToString("N0") }, new[] { "captured with no translation", file.WithoutValue.Count.ToString("N0") },
        }), withLeft: false);

        // 2-4. the terms, the captured keys, the checks: the extraction's own main pass over the lines the file holds
        bool termsReached = false, textsReached = false;
        var termsSeen = new Dictionary<string, string>(StringComparer.Ordinal);
        input.Progress?.Begin("terms", "question");
        var pass = OptimizationPass.Run(file, input.SourceLanguage, input.TargetLanguage, input.GameName, input.Ask, input.TranslateCaptured,
            lap: null,
            checking: (stage, soFar) =>
            {
                if (textsReached) { input.Progress?.Part(stage); return; }
                textsReached = true;
                var captured = input.TranslateCaptured ? file.WithoutValue.Where(soFar.ContainsKey).Select(k => k + "\u001F" + soFar[k]).ToList() : new List<string>();
                Reach("captured", Fingerprint.Of(new[] { input.TranslateCaptured ? "asked" : "not asked" }.Concat(captured)), captured.Count,
                    input.TranslateCaptured ? $"captured texts: {captured.Count:N0} translated" : "captured texts: not asked",
                    () => new PhaseResult(new[] { "Text", "Translation" }, captured.Select(c => (IReadOnlyList<string>)c.Split('\u001F')).ToList()), withLeft: true);
                input.Progress?.Begin("controls", "question");
                input.Progress?.Part(stage);
            },
            tokensFound: input.Answers?.TokensFound, syntaxFound: input.Answers?.SyntaxFound,
            termsKnown: terms =>
            {
                if (termsReached) return;
                termsReached = true;
                foreach (var (id, word) in terms) termsSeen[id] = word;
                Reach("terms", Fingerprint.Of(terms.OrderBy(t => t.Key, StringComparer.Ordinal).Select(t => t.Key + "\u001F" + t.Value)), terms.Count, $"terms: {terms.Count:N0} written between the game's signs have a word",
                    () => new PhaseResult(new[] { "Term", "Word" }, terms.OrderBy(t => t.Key, StringComparer.Ordinal).Select(t => (IReadOnlyList<string>)new[] { t.Key, t.Value }).ToList()), withLeft: true);
                input.Progress?.Begin("captured", "text", input.TranslateCaptured ? file.WithoutValue.Count : 0);
            });
        steps.Add($"terms: {pass.Terms.Count:N0} hold a word ({pass.TermsByPeople:N0} read in a person's lines, {pass.TermsByMachineLines:N0} in the machine's, {pass.TermsFromFile:N0} from the file's own line, {pass.TermsAsked:N0} asked)");
        steps.Add($"checks: {pass.Rewritten:N0} lines rewritten, {pass.ToRead.Count:N0} to read");
        var rewritten = pass.Lines.Where((p, i) => i < file.Lines.Count && !ReferenceEquals(p.Value.Value, file.Lines[i].Value.Value) && p.Value.Value != file.Lines[i].Value.Value && !string.IsNullOrEmpty(file.Lines[i].Value.Value))
            .Select(p => p.Key).ToList();
        Reach("controls", Fingerprint.Of(pass.Lines.Select(p => p.Key + "\u001F" + p.Value.Value + "\u001F" + p.Value.Term).Concat(pass.ToRead.Select(t => t.Key + "\u001F" + t.Why))), pass.Lines.Count, steps[^1],
            () => new PhaseResult(new[] { "Text", "What" }, rewritten.Select(k => (IReadOnlyList<string>)new[] { k, "rewritten: " + pass.Lines.First(p => p.Key == k).Value.Value }).Concat(pass.ToRead.Where(t => t.Kind is "check" or "term").Select(t => (IReadOnlyList<string>)new[] { t.Key, "to read: " + t.Why })).ToList()),
            withLeft: true);

        // 5. the templates, deduced from the lines: no question
        guard?.Check("the templates");
        input.Progress?.Begin("templates", "line", pass.Lines.Count);
        var deduction = TemplateDeduction.Run(pass.Lines);
        var toRead = pass.ToRead.ToList();
        var lines = pass.Lines.ToList();
        var retired = new List<string>();
        // the person's lines the repasses brought in line, then those the templates take out (§18)
        var validatedTouched = new Dictionary<string, string>(pass.Validated ?? new Dictionary<string, string>(), StringComparer.Ordinal);
        var at = new Dictionary<string, int>(StringComparer.Ordinal);
        for (int i = 0; i < lines.Count; i++) at[lines[i].Key] = i;
        // a line a template reproduces word for word, or one brought in line with a validated template, leaves the file — a person's too (user, 2026-11-24, §18): the display shows
        // it as before, or the way most of their own lines say it; a person's line is recorded with its words so that Apply touches it only if they are still the same. A term and an S never leave.
        foreach (var template in deduction.Templates)
            foreach (var key in template.Covered.Concat(template.HarmonizedLines))
            {
                if (!at.TryGetValue(key, out int place)) continue;
                var covered = lines[place].Value;
                string tag = string.IsNullOrEmpty(covered.Tag) ? "A" : covered.Tag!;
                if (covered.Term || !Merge.IsGameLine(tag) || tag == "S" || retired.Contains(key, StringComparer.Ordinal)) continue;
                // the words the FILE held: a line a repass already brought in line keeps the words it was read with
                if (Merge.IsByHand(tag, covered.Value ?? "")) validatedTouched.TryAdd(key, covered.Value ?? "");
                retired.Add(key);
            }

        var retiredSet = new HashSet<string>(retired, StringComparer.Ordinal);
        lines = lines.Where(p => !retiredSet.Contains(p.Key)).ToList();
        var present = new HashSet<string>(lines.Select(p => p.Key), StringComparer.Ordinal);
        int templatesAdded = 0;
        foreach (var template in deduction.Templates)
            // a template a person's lines decided is theirs too: validated (H)
            if (present.Add(template.Key)) { lines.Add(new KeyValuePair<string, TranslationLine>(template.Key, new TranslationLine(template.Value, template.Validated ? "H" : "A"))); templatesAdded++; }
        foreach (var (key, value) in deduction.NewLines)
            if (present.Add(key)) lines.Add(new KeyValuePair<string, TranslationLine>(key, new TranslationLine(value, deduction.IsValidatedNewLine(key) ? "H" : "A")));
        steps.Add($"templates: {deduction.Templates.Count:N0} deduced, {retired.Count:N0} lines taken out (a template reproduces them), {deduction.NewLines.Count:N0} texts no line held added");
        Reach("templates", Fingerprint.Of(deduction.Templates.Select(t => t.Key + "\u001F" + t.Value + "\u001F" + t.Covered.Count).Concat(deduction.NewLines.Select(n => n.Key + "\u001F" + n.Value))), deduction.Templates.Count, steps[^1],
            () => new PhaseResult(new[] { "Template", "Translation", "Lines it reproduces" }, deduction.Templates.Select(t => (IReadOnlyList<string>)new[] { t.Key, t.Value, t.Covered.Count.ToString("N0") }).ToList()), withLeft: false);

        // 6. the links, last: found in the text the lines end with
        guard?.Check("the links");
        input.Progress?.Begin("links", "line", lines.Count);
        var linking = LineLinks.Run(lines, 2);
        toRead.AddRange(linking.ToRead);
        foreach (var problem in linking.Problems) steps.Add("links: " + problem);

        var previous = new Dictionary<string, TranslationLine>(StringComparer.Ordinal);
        foreach (var p in file.Lines) previous[p.Key] = p.Value;
        var header = new ColdFileHeader(input.GameName, input.SteamId ?? file.Header.SteamId, input.SourceLanguage, input.TargetLanguage, file.Header.Uuid ?? Guid.NewGuid().ToString());
        var skipped = new List<ColdFileSkip>();
        var composed = ColdFile.Compose(header, linking.Lines, file.Lists, file.Tokens, file.Variables, skipped, new List<string>(), key => previous.TryGetValue(key, out var held) ? held : null);
        foreach (var skip in composed.Skipped) toRead.Add(new ToReadLine(skip.Key, "line", "it cannot be written in the format 2: " + skip.Why));
        steps.Add($"links: {linking.Linked:N0} lines linked, {linking.ToRead.Count:N0} to read");
        steps.Add($"file: format {composed.Format}, {composed.Lines.Count:N0} lines, {composed.Skipped.Count:N0} left out");
        Reach("links", Fingerprint.Of(new[] { composed.Json }), linking.Linked, steps[^1],
            () => new PhaseResult(new[] { "Text", "Linked" }, linking.Lines.Where(p => p.Value.Links is { Count: > 0 }).Select(p => (IReadOnlyList<string>)new[] { p.Key, p.Value.Links!.Count.ToString("N0") + " links" }).ToList()), withLeft: false);

        return new OptimizationChainResult(composed.Json, retired, toRead, steps, composed.Skipped, composed.Lines.Count, linking.Linked, pass.Rewritten, deduction.Templates.Count, validatedTouched);
    }
}
