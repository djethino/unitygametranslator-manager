namespace UnityGameTranslator.Manager.Core.Checks;

/// <summary>
/// Runs the Manager's own decisions against the answers they are supposed to give.
///
/// 🔴 **Why this exists at all.** Three of the four products carry checks — the mod's
/// Core.Checks, the socle's Common.Checks, the site's 635 tests — and the Manager carried none.
/// That is not a coincidence to note in passing: on 2026-09-02, four regressions in a row were
/// introduced here in one session, each one a rule that lived in a comment two hundred lines from
/// the code that had to obey it. The site was edited the same day and broke nothing.
///
/// ⚠ **What belongs here, and what cannot.** A rule that can be asked a question and answers
/// without a window, a disk or a network. Everything of that shape should end up in Core and get
/// its cases here; a decision left inside MainWindow is a decision no check can reach, which is
/// the argument for moving it, not for skipping it.
///
/// Run with `dotnet run` from this folder. The exit code is what a script should read.
/// </summary>
internal static class Program
{
    private static int _failures;

    private static int Main(string[] args)
    {
        // `dotnet run -- unicode-list [file]`: the calls of the runtime's Unicode still in the extraction.
        if (args.Length >= 1 && args[0] == "unicode-list")
            return RuntimeUnicodeChecks.List(args.Length >= 2 ? args[1] : null);

        // `dotnet run -- silent-list [file]`: where the silent catches of the Manager are.
        if (args.Length >= 1 && args[0] == "silent-list")
            return SilentCatchChecks.List(args.Length >= 2 ? args[1] : null);

        Run("RuntimeUnicodeChecks.Run", RuntimeUnicodeChecks.Run);
        Run("SituationChecks.SituationsAGameCanBeIn", SituationChecks.SituationsAGameCanBeIn);
        Run("SituationChecks.SomethingHereThatCannotRun", SituationChecks.SomethingHereThatCannotRun);
        Run("SituationChecks.WhatASecondLineSays", SituationChecks.WhatASecondLineSays);
        Run("SituationChecks.WhatABranchSays", SituationChecks.WhatABranchSays);
        Run("StandingChecks.WhereThisAccountStands", StandingChecks.WhereThisAccountStands);
        Run("PluginWriteChecks.WhenTheModWouldBeWritten", PluginWriteChecks.WhenTheModWouldBeWritten);
        Run("TranslationChoiceChecks.WhichTranslationAGameWouldGet", TranslationChoiceChecks.WhichTranslationAGameWouldGet);
        Run("TranslationChoiceChecks.WhenNothingIsWaiting", TranslationChoiceChecks.WhenNothingIsWaiting);
        Run("TranslationChoiceChecks.OneFigureForUnpublishedLines", TranslationChoiceChecks.OneFigureForUnpublishedLines);
        Run("LanguagePairChecks.WhichLanguagesAGameShows", LanguagePairChecks.WhichLanguagesAGameShows);
        Run("PublishLanguagesChecks.WhichLanguagesAPublicationTravelsUnder", PublishLanguagesChecks.WhichLanguagesAPublicationTravelsUnder);
        Run("PublishLanguagesChecks.WhatASourceMayBe", PublishLanguagesChecks.WhatASourceMayBe);
        Run("ModelOrderChecks.HowModelsAreRanked", ModelOrderChecks.HowModelsAreRanked);
        Run("ModelOrderChecks.WhichRowsCarryAMark", ModelOrderChecks.WhichRowsCarryAMark);
        Run("UserDataChecks.WhichFilesAreTheModsInterface", UserDataChecks.WhichFilesAreTheModsInterface);
        Run("ConfigContractChecks.WhatAGamesConfigSays", ConfigContractChecks.WhatAGamesConfigSays);
        Run("ConfigContractChecks.WhatThisToolWritesStaysWhatWasAsked", ConfigContractChecks.WhatThisToolWritesStaysWhatWasAsked);
        Run("ConfigContractChecks.TheModsAiTuning", ConfigContractChecks.TheModsAiTuning);
        Run("ConfigContractChecks.TheTargetChosenForAGameIsTheOneWritten", ConfigContractChecks.TheTargetChosenForAGameIsTheOneWritten);
        Run("ConfigContractChecks.TheSourceLanguageIsDeclaredNeverGuessed", ConfigContractChecks.TheSourceLanguageIsDeclaredNeverGuessed);
        Run("ConfigContractChecks.TheConfirmedGameRoundTrips", ConfigContractChecks.TheConfirmedGameRoundTrips);
        Run("ConfigContractChecks.EveryShortcutOfTheContractIsListed", ConfigContractChecks.EveryShortcutOfTheContractIsListed);
        Run("ConfigContractChecks.ShortcutsFillThenReplace", ConfigContractChecks.ShortcutsFillThenReplace);
        Run("ConfigContractChecks.TheInterfaceFileFollowsTheAct", ConfigContractChecks.TheInterfaceFileFollowsTheAct);
        Run("MomentsContractChecks.WhatTheFileSaysAfterEachMoment", MomentsContractChecks.WhatTheFileSaysAfterEachMoment);
        Run("TextsSeenContractChecks.WhatAGameShowed", TextsSeenContractChecks.WhatAGameShowed);
        Run("InstallLedgerChecks.WhatTheToolRemembersDoing", InstallLedgerChecks.WhatTheToolRemembersDoing);
        Run("InstallLedgerChecks.WhatAnUnreadableMemoryBecomes", InstallLedgerChecks.WhatAnUnreadableMemoryBecomes);
        Run("ProbeMemoryChecks.WhatARememberedReadAnswers", ProbeMemoryChecks.WhatARememberedReadAnswers);
        Run("GameAssetsChecks.WhatAPackPutsIntoAGame", GameAssetsChecks.WhatAPackPutsIntoAGame);
        Run("GameAssetsChecks.WhatTheTranslationFileKeeps", GameAssetsChecks.WhatTheTranslationFileKeeps);
        Run("GameAssetsChecks.WhatASystemFontExportCarries", GameAssetsChecks.WhatASystemFontExportCarries);
        Run("PackTargetChecks.WhichGameAPackGoesTo", PackTargetChecks.WhichGameAPackGoesTo);
        Run("GameAssetsChecks.WhichFontsAProtonGameSees", GameAssetsChecks.WhichFontsAProtonGameSees);
        Run("WineChecks.WhereTheOverrideGoes", WineChecks.WhereTheOverrideGoes);
        Run("ModFormatChecks.ReadFromTheAssembly", ModFormatChecks.ReadFromTheAssembly);
        Run("NativeLaunchChecks.HowALinuxGameStartsItsLoader", NativeLaunchChecks.HowALinuxGameStartsItsLoader);
        Run("NativeLaunchChecks.TheStartFileThroughAGameUpdate", NativeLaunchChecks.TheStartFileThroughAGameUpdate);
        Run("MacChecks.WhatAMacBinaryRunsAs", MacChecks.WhatAMacBinaryRunsAs);
        Run("MacChecks.WhatABundleSays", MacChecks.WhatABundleSays);
        Run("MacChecks.AGameInABundle", MacChecks.AGameInABundle);
        Run("MacChecks.BepInExIl2CppOnAMac", MacChecks.BepInExIl2CppOnAMac);
        Run("MacChecks.WhereTheModArchiveGoes", MacChecks.WhereTheModArchiveGoes);
        Run("WinePrefixChecks.WhatThePrefixHolds", WinePrefixChecks.WhatThePrefixHolds);
        Run("WinePrefixChecks.WhatASharedBottleHolds", WinePrefixChecks.WhatASharedBottleHolds);
        Run("MacChecks.HowTheMacAppUpdates", MacChecks.HowTheMacAppUpdates);
        Run("MacChecks.WhichWineGameRuns", MacChecks.WhichWineGameRuns);
        Run("SetupWayChecks.WhenTheSetupHasBeenAnswered", SetupWayChecks.WhenTheSetupHasBeenAnswered);
        Run("HotkeySettleChecks.WhenTheKeyMovesInTheGame", HotkeySettleChecks.WhenTheKeyMovesInTheGame);
        Run("PreferenceFieldsChecks.WhatAGamesAnswersAreFor", PreferenceFieldsChecks.WhatAGamesAnswersAreFor);
        Run("ForkOriginChecks.WhereTheFileCameFrom", ForkOriginChecks.WhereTheFileCameFrom);
        Run("PublishGameChecks.WhatAPublicationSaysAboutItsGame", PublishGameChecks.WhatAPublicationSaysAboutItsGame);
        Run("DownloadOriginsChecks.WhereADownloadMayStart", DownloadOriginsChecks.WhereADownloadMayStart);
        Run("DownloadOriginsChecks.WhereADownloadMayLand", DownloadOriginsChecks.WhereADownloadMayLand);
        Run("RateLimitChecks.WhenGitHubSaysWait", RateLimitChecks.WhenGitHubSaysWait);
        // ⚠ The scroll edge is NOT checked here any more: it moved to the socle on 2026-09-12, so
        // the mod and the Manager share one answer rather than two that can drift. Its cases are
        // `EdgeGiveChecks` in common/tests, run by `./verify-common.ps1`.
        Run("DetectionChecks.WhatMakesAFolderAGame", DetectionChecks.WhatMakesAFolderAGame);
        Run("DetectionChecks.HowFarBelowAFolderWeLook", DetectionChecks.HowFarBelowAFolderWeLook);
        Run("DetectionChecks.OneFolderThroughTwoDoors", DetectionChecks.OneFolderThroughTwoDoors);
        Run("DetectionChecks.ABundleWithItsDataLinkedBeside", DetectionChecks.ABundleWithItsDataLinkedBeside);
        Run("LinuxIconChecks.WhereALinuxGameKeepsItsIcon", LinuxIconChecks.WhereALinuxGameKeepsItsIcon);
        Run("DetectionChecks.WhatAStoreManifestNames", DetectionChecks.WhatAStoreManifestNames);
        Run("EpicChecks.WhatTheInstallLogSays", EpicChecks.WhatTheInstallLogSays);
        Run("RuntimeLibrariesChecks.WhatAGameLacks", RuntimeLibrariesChecks.WhatAGameLacks);
        Run("LaunchWatchChecks.WhenAStartingGameIsGivenBack", LaunchWatchChecks.WhenAStartingGameIsGivenBack);
        Run("RunningGameChecks.HowALinuxGameIsSeenRunning", RunningGameChecks.HowALinuxGameIsSeenRunning);
        Run("SettingsDraftChecks.WhenADraftIsWaiting", SettingsDraftChecks.WhenADraftIsWaiting);
        Run("RuntimeLibrariesChecks.WhatGoesBesideAGame", RuntimeLibrariesChecks.WhatGoesBesideAGame);
        Run("RuntimeLibrariesChecks.WhichCopiesMayBeUsed", RuntimeLibrariesChecks.WhichCopiesMayBeUsed);
        Run("DropdownChecks.OnlyTheProgramsOwnDropdown", DropdownChecks.OnlyTheProgramsOwnDropdown);
        Run("DropdownChecks.RowsAreNeverRebuiltOnRefill", DropdownChecks.RowsAreNeverRebuiltOnRefill);
        Run("DropdownChecks.LoopsAreNeverRunAsync", DropdownChecks.LoopsAreNeverRunAsync);
        Run("LoaderPickChecks.WhichLoaderIsUsed", LoaderPickChecks.WhichLoaderIsUsed);
        Run("LoaderPickChecks.NoLoaderHeldByTheWindow", LoaderPickChecks.NoLoaderHeldByTheWindow);
        Run("LoaderPickChecks.WhatACardAnswerHolds", LoaderPickChecks.WhatACardAnswerHolds);
        Run("RuntimeLibrariesChecks.WhichRuntimeIsTooOld", RuntimeLibrariesChecks.WhichRuntimeIsTooOld);
        Run("RuntimeLibrariesChecks.WhatIsSaidOnce", RuntimeLibrariesChecks.WhatIsSaidOnce);
        Run("RuntimeLibrariesChecks.WhichProfileServesAGame", RuntimeLibrariesChecks.WhichProfileServesAGame);
        Run("RuntimeLibrariesChecks.HowALoaderIsTold", RuntimeLibrariesChecks.HowALoaderIsTold);
        Run("RuntimeLibrariesChecks.WhatStillStandsAfterwards", RuntimeLibrariesChecks.WhatStillStandsAfterwards);
        Run("UnitySignatureChecks.WhatCountsAsSignedByUnity", UnitySignatureChecks.WhatCountsAsSignedByUnity);
        Run("UnitySignatureChecks.WhoIsUnity", UnitySignatureChecks.WhoIsUnity);
        Run("EngineModulesChecks.WhatTheEngineTells", EngineModulesChecks.WhatTheEngineTells);
        Run("EngineModulesChecks.WhichReleasesFit", EngineModulesChecks.WhichReleasesFit);
        Run("EngineModulesChecks.WhatUnitysIndexSays", EngineModulesChecks.WhatUnitysIndexSays);
        Run("EngineModulesChecks.HowUnitysPackageIsRead", EngineModulesChecks.HowUnitysPackageIsRead);
        Run("UninstallChecks.WhereTheLoaderTreeIs", UninstallChecks.WhereTheLoaderTreeIs);
        Run("UninstallChecks.ThePatcherLeavesWithTheMod", UninstallChecks.ThePatcherLeavesWithTheMod);
        Run("BenchChecks.APerfectAnswerPassesEveryCase", BenchChecks.APerfectAnswerPassesEveryCase);
        Run("BenchKeyChecks.EveryBenchRequestCarriesTheKey", BenchKeyChecks.EveryBenchRequestCarriesTheKey);
        Run("LineEndingChecks.OneFingerprintWhateverTheLineEndings", LineEndingChecks.OneFingerprintWhateverTheLineEndings);
        Run("MonoBehaviourScriptsChecks.TheClassOfAMonoBehaviour", MonoBehaviourScriptsChecks.TheClassOfAMonoBehaviour);
        Run("SceneTreeChecks.TheParentOfAnObject", SceneTreeChecks.TheParentOfAnObject);
        Run("InventoryReadingChecks.CodeLiterals", InventoryReadingChecks.CodeLiterals);
        Run("InventoryReadingChecks.LooseFilesAndZips", InventoryReadingChecks.LooseFilesAndZips);
        Run("InventoryReadingChecks.Deciphering", InventoryReadingChecks.Deciphering);
        Run("InventoryReadingChecks.Obfuscation", InventoryReadingChecks.Obfuscation);
        Run("IdentifierUnitsChecks.Run", IdentifierUnitsChecks.Run);
        Run("UnitsChecks.FileOrder", UnitsChecks.FileOrder);
        Run("UnitsChecks.Documents", UnitsChecks.Documents);
        Run("UnitsChecks.Tables", UnitsChecks.Tables);
        Run("UnitsChecks.Units", UnitsChecks.Units);
        Run("ExtractionQuestionsChecks.Record", ExtractionQuestionsChecks.Record);
        Run("ExtractionQuestionsChecks.Routing", ExtractionQuestionsChecks.Routing);
        Run("ExtractionQuestionsChecks.Objects", ExtractionQuestionsChecks.Objects);
        Run("ExtractionQuestionsChecks.Families", ExtractionQuestionsChecks.Families);
        Run("ExtractionStepsChecks.Transforms", ExtractionStepsChecks.Transforms);
        Run("ExtractionStepsChecks.Shaping", ExtractionStepsChecks.Shaping);
        Run("ExtractionStepsChecks.Holes", ExtractionStepsChecks.Holes);
        Run("ExtractionStepsChecks.Selection", ExtractionStepsChecks.Selection);
        Run("CodeFactsChecks.Reading", CodeFactsChecks.Reading);
        Run("GameTokensChecks.Tokens", GameTokensChecks.Tokens);
        Run("GameTokensChecks.Markup", GameTokensChecks.Markup);
        Run("GameTokensChecks.Variables", GameTokensChecks.Variables);
        Run("GameRecipesChecks.Recipes", GameRecipesChecks.Recipes);
        Run("GameRecipesChecks.Pieces", GameRecipesChecks.Pieces);
        Run("InventoryMemoryChecks.Grows", InventoryMemoryChecks.Grows);
        Run("GameExtractionChecks.Keys", GameExtractionChecks.Keys);
        Run("GameExtractionChecks.Writing", GameExtractionChecks.Writing);
        Run("ColdFileChecks.Assembling", ColdFileChecks.Assembling);
        Run("GameGlossaryChecks.Terms", GameGlossaryChecks.Terms);
        Run("QuestionLedgerChecks.Recording", QuestionLedgerChecks.Recording);
        Run("QuestionLedgerChecks.Durability", QuestionLedgerChecks.Durability);
        Run("TemplateNamesChecks.OneNameOneList", TemplateNamesChecks.OneNameOneList);
        Run("ListEntryNotesChecks.Notes", ListEntryNotesChecks.Notes);
        Run("TemplateInductionChecks.Names", TemplateInductionChecks.Names);
        Run("PassGuardChecks.Owing", PassGuardChecks.Owing);
        Run("PassGuardChecks.Announcing", PassGuardChecks.Announcing);
        Run("OllamaProbeChecks.Finding", OllamaProbeChecks.Finding);
        Run("PassAskerChecks.Resuming", PassAskerChecks.Resuming);
        Run("ColdChainAnswersChecks.Asking", ColdChainAnswersChecks.Asking);
        Run("ColdChainAnswersChecks.State", ColdChainAnswersChecks.State);
        Run("FamiliesChecks.Reading", FamiliesChecks.Reading);
        Run("FamiliesChecks.Step", FamiliesChecks.Step);
        Run("FamiliesChecks.Reusing", FamiliesChecks.Reusing);
        Run("PassModelChecks.Asking", PassModelChecks.Asking);
        Run("PassModelChecks.GivingTheServerBack", PassModelChecks.GivingTheServerBack);
        Run("StuckQuestionChecks.Cutting", StuckQuestionChecks.Cutting);
        Run("PassModelChecks.Reasoning", PassModelChecks.Reasoning);
        Run("DerivedLinesChecks.Deriving", DerivedLinesChecks.Deriving);
        Run("LineQuestionChecks.Asking", LineQuestionChecks.Asking);
        Run("GlossaryQuestionsChecks.Asking", GlossaryQuestionsChecks.Asking);
        Run("MainPassChecks.Running", MainPassChecks.Running);
        Run("CapitalsChecks.Asking", CapitalsChecks.Asking);
        Run("CaseVariantsChecks.Asking", CaseVariantsChecks.Asking);
        Run("LexiconSplitsChecks.Finding", LexiconSplitsChecks.Finding);
        Run("LexiconSplitsChecks.SameAsCountingEveryPair", LexiconSplitsChecks.SameAsCountingEveryPair);
        Run("LexiconQuestionChecks.Asking", LexiconQuestionChecks.Asking);
        Run("LexiconRepassChecks.Asking", LexiconRepassChecks.Asking);
        Run("MixedWordsChecks.Asking", MixedWordsChecks.Asking);
        Run("RefusedLineChecks.Repairing", RefusedLineChecks.Repairing);
        Run("NameRealignChecks.Realigning", NameRealignChecks.Realigning);
        Run("TextHoldsChecks.Edges", TextHoldsChecks.Edges);
        Run("WordSequenceChecks.SameAsTheRegularExpression", WordSequenceChecks.SameAsTheRegularExpression);
        Run("WordSequenceChecks.WordsAsLetters", WordSequenceChecks.WordsAsLetters);
        Run("WordSequenceChecks.TagNames", WordSequenceChecks.TagNames);
        Run("WordSequenceChecks.SameAsEveryPlace", WordSequenceChecks.SameAsEveryPlace);
        Run("WrapperMarksChecks.Keeping", WrapperMarksChecks.Keeping);
        Run("GameLooseFilesChecks.Reading", GameLooseFilesChecks.Reading);
        Run("EarlierAnswersChecks.NamesAreMeasuredOnEarlierAnswers", EarlierAnswersChecks.NamesAreMeasuredOnEarlierAnswers);
        Run("CodeNamesChecks.SameAsTheRegularExpressions", CodeNamesChecks.SameAsTheRegularExpressions);
        Run("CodeNamesChecks.TheRuleOfTheLanguage", CodeNamesChecks.TheRuleOfTheLanguage);
        Run("CodeNamesChecks.Identifiers", CodeNamesChecks.Identifiers);
        Run("StreamedAnswerChecks.Waiting", StreamedAnswerChecks.Waiting);
        Run("StreamedAnswerChecks.Failures", StreamedAnswerChecks.Failures);
        Run("StreamedAnswerChecks.Usage", StreamedAnswerChecks.Usage);
        Run("StreamedAnswerChecks.Models", StreamedAnswerChecks.Models);
        Run("StreamedAnswerChecks.Screens", StreamedAnswerChecks.Screens);
        Run("StoppedPassJournalChecks.Stops", StoppedPassJournalChecks.Stops);
        Run("PassWaitChecks.Waiting", PassWaitChecks.Waiting);
        Run("SmartCardChecks.Offers", SmartCardChecks.Offers);
        Run("SmartCardChecks.Resumed", SmartCardChecks.Resumed);
        Run("SmartCardChecks.Following", SmartCardChecks.Following);
        Run("SmartCardChecks.GameRuns", SmartCardChecks.GameRuns);
        Run("Il2CppChecks.Metadata", Il2CppChecks.Metadata);
        Run("Il2CppChecks.AuditedPackages", Il2CppChecks.AuditedPackages);
        Run("CrashAndTemplateChecks.Templates", CrashAndTemplateChecks.Templates);
        Run("CrashAndTemplateChecks.Crash", CrashAndTemplateChecks.Crash);
        Run("ColumnWidthChecks.Fit", ColumnWidthChecks.Fit);
        Run("PrototypeInventoryChecks.Choosing", PrototypeInventoryChecks.Choosing);
        Run("PrototypeInventoryChecks.Witness", PrototypeInventoryChecks.Witness);
        Run("FormatGuardChecks.Doors", FormatGuardChecks.Doors);
        Run("FormatGuardChecks.Ancestor", FormatGuardChecks.Ancestor);
        Run("FormatGuardChecks.ContentNotStamp", FormatGuardChecks.ContentNotStamp);
        Run("FormatGuardChecks.ReadsTheFieldsOfTheFormat2", FormatGuardChecks.ReadsTheFieldsOfTheFormat2);
        Run("SmartStartChecks.Words", SmartStartChecks.Words);
        Run("SameNameChecks.Notes", SameNameChecks.Notes);
        Run("GivenLinesChecks.NeverAskedAgain", GivenLinesChecks.NeverAskedAgain);
        Run("GivenLinesChecks.WhatTheirLinesSayAboutATermIsNotAsked", GivenLinesChecks.WhatTheirLinesSayAboutATermIsNotAsked);
        Run("SmartCompletionChecks.CompletesWithoutTouchingWhatIsValidated", SmartCompletionChecks.CompletesWithoutTouchingWhatIsValidated);
        Run("SmartCompletionChecks.RefusesWhatItCannotPutTogether", SmartCompletionChecks.RefusesWhatItCannotPutTogether);
        Run("SmartCompletionChecks.NothingWaitsOnceApplied", SmartCompletionChecks.NothingWaitsOnceApplied);
        Run("SmartCompletionChecks.StartFromZero", SmartCompletionChecks.StartFromZero);
        Run("SmartCompletionChecks.StartFromZeroEverythingEndToEnd", SmartCompletionChecks.StartFromZeroEverythingEndToEnd);
        Run("SmartCompletionChecks.WritesAsASmartCompletion", SmartCompletionChecks.WritesAsASmartCompletion);
        Run("LineEndingChecks.ManyWaysOneFile", LineEndingChecks.ManyWaysOneFile);
        Run("PublishFormatChecks.Wall", PublishFormatChecks.Wall);
        Run("ReplyFormsChecks.RealShapes", ReplyFormsChecks.RealShapes);
        Run("SmartReuseChecks.ForTheModelsChosenNow", SmartReuseChecks.ForTheModelsChosenNow);
        Run("NothingKeptChecks.Saying", NothingKeptChecks.Saying);
        Run("NothingKeptChecks.NoFileWithoutALine", NothingKeptChecks.NoFileWithoutALine);
        Run("PhaseChecks.Phases", PhaseChecks.Phases);
        Run("PhaseChecks.Erasing", PhaseChecks.Erasing);
        Run("PhaseChecks.Reading", PhaseChecks.Reading);
        Run("SmartKindWordsChecks.Words", SmartKindWordsChecks.Words);
        Run("OptimizationInputChecks.Reading", OptimizationInputChecks.Reading);
        Run("OptimizationInputChecks.Refusing", OptimizationInputChecks.Refusing);
        Run("ColdFileLinksChecks.Writing", ColdFileLinksChecks.Writing);
        Run("OptimizationScreenChecks.Wiring", OptimizationScreenChecks.Wiring);
        Run("OptimizationChainChecks.Assembling", OptimizationChainChecks.Assembling);
        Run("OptimizationChainChecks.Applying", OptimizationChainChecks.Applying);
        Run("OptimizationChainChecks.Resuming", OptimizationChainChecks.Resuming);
        Run("OptimizationPassChecks.Terms", OptimizationPassChecks.Terms);
        Run("OptimizationPassChecks.Checks", OptimizationPassChecks.Checks);
        Run("OptimizationPassChecks.Links", OptimizationPassChecks.Links);
        Run("MainPassExistingChecks.Existing", MainPassExistingChecks.Existing);
        Run("MainPassExistingChecks.Terms", MainPassExistingChecks.Terms);
        Run("OptimizationPlanChecks.Planning", OptimizationPlanChecks.Planning);
        Run("OptimizationPlanChecks.Phases", OptimizationPlanChecks.Phases);
        Run("TemplateDeductionChecks.Deducing", TemplateDeductionChecks.Deducing);
        Run("TemplateDeductionChecks.Changes", TemplateDeductionChecks.Changes);
        Run("PassProgressChecks.Counting", PassProgressChecks.Counting);
        Run("PassProgressChecks.ReadBack", PassProgressChecks.ReadBack);
        Run("PassProgressChecks.Clock", PassProgressChecks.Clock);
        Run("PassProgressChecks.Quiet", PassProgressChecks.Quiet);
        Run("ReplyFormsChecks.Values", ReplyFormsChecks.Values);
        Run("ReplyFormsChecks.NotAnAnswer", ReplyFormsChecks.NotAnAnswer);
        Run("ReplyFormsChecks.Truncated", ReplyFormsChecks.Truncated);
        Run("ReplyFormsChecks.Incomplete", ReplyFormsChecks.Incomplete);
        Run("TermDelimitersChecks.Finding", TermDelimitersChecks.Finding);
        Run("TermDelimitersChecks.Syntax", TermDelimitersChecks.Syntax);
        Run("PromptBudgetChecks.Counting", PromptBudgetChecks.Counting);
        Run("PromptBudgetChecks.Cutting", PromptBudgetChecks.Cutting);
        Run("PromptBudgetChecks.Reading", PromptBudgetChecks.Reading);
        Run("PromptBudgetChecks.Fitting", PromptBudgetChecks.Fitting);
        Run("PromptBudgetChecks.Merging", PromptBudgetChecks.Merging);
        Run("PromptBudgetChecks.Grouping", PromptBudgetChecks.Grouping);
        Run("PassModelChecks.Calibrating", PassModelChecks.Calibrating);
        Run("GivenBackChecks.Asking", GivenBackChecks.Asking);
        Run("BareTermsChecks.Reading", BareTermsChecks.Reading);
        Run("BareTermsChecks.FoundWhereverItStands", BareTermsChecks.FoundWhereverItStands);
        Run("BareTermsChecks.HeadOfAName", BareTermsChecks.HeadOfAName);
        Run("BareTermsChecks.Boundaries", BareTermsChecks.Boundaries);
        Run("BareTermsChecks.Asking", BareTermsChecks.Asking);
        Run("SourceLeftChecks.Reading", SourceLeftChecks.Reading);
        Run("FinalMarkChecks.Marking", FinalMarkChecks.Marking);
        Run("SmartPassChecks.Planning", SmartPassChecks.Planning);
        Run("SmartPassChecks.Running", SmartPassChecks.Running);
        Run("SmartPassChecks.NoRealServer", SmartPassChecks.NoRealServer);
        Run("SmartScreenChecks.Reading", SmartScreenChecks.Reading);
        Run("SmartActionCasesChecks.Cases", SmartActionCasesChecks.Cases);
        Run("StructuredAskChecks.Asking", StructuredAskChecks.Asking);
        Run("SmartActionRunnerChecks.Running", SmartActionRunnerChecks.Running);
        Run("ManagerLoadedModelsChecks.LettingGo", ManagerLoadedModelsChecks.LettingGo);
        Run("SmartSettingsChecks.Keeping", SmartSettingsChecks.Keeping);
        Run("SmartSettingsChecks.Tuning", SmartSettingsChecks.Tuning);
        Run("DecisionChecks.Questions", DecisionChecks.Questions);
        Run("DecisionChecks.Settings", DecisionChecks.Settings);
        Run("DecisionChecks.Severity", DecisionChecks.Severity);
        Run("DecisionChecks.Server", DecisionChecks.Server);
        Run("DecisionChecks.Pass", DecisionChecks.Pass);
        Run("ClassShapesChecks.WhatUnitySerializes", ClassShapesChecks.WhatUnitySerializes);
        Run("GameTextAssetsChecks.WhatATextAssetIs", GameTextAssetsChecks.WhatATextAssetIs);
        Run("GameTextAssetsChecks.ReadFromFiles", GameTextAssetsChecks.ReadFromFiles);
        Run("GameTextAssetsChecks.ARefusalIsNamed", GameTextAssetsChecks.ARefusalIsNamed);
        Run("GameTextAssetsChecks.TheWalkKeepsTheFilesVersion", GameTextAssetsChecks.TheWalkKeepsTheFilesVersion);
        Run("SilentCatchChecks.NothingSwallowed", SilentCatchChecks.NothingSwallowed);

        Console.WriteLine();
        if (_failures == 0)
        {
            Console.WriteLine("All checks passed.");
            return 0;
        }

        Console.WriteLine($"{_failures} check(s) FAILED.");
        return 1;
    }

    /// <summary>
    /// One section of checks. A section that THROWS is a failure named after it, and the sections after it still run: a check that raises instead of failing
    /// must not hide every check behind it (a mutation that crashes the suite said nothing about the rest).
    /// </summary>
    private static void Run(string section, Action checks)
    {
        try { checks(); }
        catch (Exception ex)
        {
            // where it threw, the first frame of OUR code: a message alone ("Unknown error") says nothing of the place
            string where = (ex.StackTrace ?? "").Split((char)10).FirstOrDefault(l => l.Contains("UnityGameTranslator", StringComparison.Ordinal))?.Trim() ?? "";
            Check(false, section + " threw", ex.GetType().Name + ": " + ex.Message.Split((char)10)[0] + (where.Length > 0 ? " — " + where : ""));
        }
    }

    internal static void Check(bool passed, string what, string why)
    {
        if (!passed) _failures++;
        Console.WriteLine($"  {(passed ? "ok  " : "FAIL")}  {what,-56}  {why}");
    }

    internal static void Section(string title)
    {
        Console.WriteLine();
        Console.WriteLine(title);
        Console.WriteLine(new string('-', title.Length));
    }
}
