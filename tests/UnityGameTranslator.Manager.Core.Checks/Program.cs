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
        // `dotnet run -- silent-list [file]`: where the silent catches of the Manager are.
        if (args.Length >= 1 && args[0] == "silent-list")
            return SilentCatchChecks.List(args.Length >= 2 ? args[1] : null);

        SituationChecks.SituationsAGameCanBeIn();
        SituationChecks.SomethingHereThatCannotRun();
        SituationChecks.WhatASecondLineSays();
        SituationChecks.WhatABranchSays();
        StandingChecks.WhereThisAccountStands();
        PluginWriteChecks.WhenTheModWouldBeWritten();
        TranslationChoiceChecks.WhichTranslationAGameWouldGet();
        TranslationChoiceChecks.WhenNothingIsWaiting();
        TranslationChoiceChecks.OneFigureForUnpublishedLines();
        LanguagePairChecks.WhichLanguagesAGameShows();
        PublishLanguagesChecks.WhichLanguagesAPublicationTravelsUnder();
        PublishLanguagesChecks.WhatASourceMayBe();
        ModelOrderChecks.HowModelsAreRanked();
        ModelOrderChecks.WhichRowsCarryAMark();
        UserDataChecks.WhichFilesAreTheModsInterface();
        ConfigContractChecks.WhatAGamesConfigSays();
        ConfigContractChecks.WhatThisToolWritesStaysWhatWasAsked();
        ConfigContractChecks.TheTargetChosenForAGameIsTheOneWritten();
        ConfigContractChecks.TheSourceLanguageIsDeclaredNeverGuessed();
        ConfigContractChecks.TheConfirmedGameRoundTrips();
        ConfigContractChecks.EveryShortcutOfTheContractIsListed();
        ConfigContractChecks.ShortcutsFillThenReplace();
        ConfigContractChecks.TheInterfaceFileFollowsTheAct();
        MomentsContractChecks.WhatTheFileSaysAfterEachMoment();
        TextsSeenContractChecks.WhatAGameShowed();
        InstallLedgerChecks.WhatTheToolRemembersDoing();
        InstallLedgerChecks.WhatAnUnreadableMemoryBecomes();
        ProbeMemoryChecks.WhatARememberedReadAnswers();
        GameAssetsChecks.WhatAPackPutsIntoAGame();
        GameAssetsChecks.WhatTheTranslationFileKeeps();
        GameAssetsChecks.WhatASystemFontExportCarries();
        PackTargetChecks.WhichGameAPackGoesTo();
        GameAssetsChecks.WhichFontsAProtonGameSees();
        WineChecks.WhereTheOverrideGoes();
        ModFormatChecks.ReadFromTheAssembly();
        NativeLaunchChecks.HowALinuxGameStartsItsLoader();
        NativeLaunchChecks.TheStartFileThroughAGameUpdate();
        MacChecks.WhatAMacBinaryRunsAs();
        MacChecks.WhatABundleSays();
        MacChecks.AGameInABundle();
        WinePrefixChecks.WhatThePrefixHolds();
        WinePrefixChecks.WhatASharedBottleHolds();
        MacChecks.HowTheMacAppUpdates();
        MacChecks.WhichWineGameRuns();
        SetupWayChecks.WhenTheSetupHasBeenAnswered();
        HotkeySettleChecks.WhenTheKeyMovesInTheGame();
        PreferenceFieldsChecks.WhatAGamesAnswersAreFor();
        ForkOriginChecks.WhereTheFileCameFrom();
        PublishGameChecks.WhatAPublicationSaysAboutItsGame();
        DownloadOriginsChecks.WhereADownloadMayStart();
        DownloadOriginsChecks.WhereADownloadMayLand();
        RateLimitChecks.WhenGitHubSaysWait();
        // ⚠ The scroll edge is NOT checked here any more: it moved to the socle on 2026-09-12, so
        // the mod and the Manager share one answer rather than two that can drift. Its cases are
        // `EdgeGiveChecks` in common/tests, run by `./verify-common.ps1`.
        DetectionChecks.WhatMakesAFolderAGame();
        DetectionChecks.HowFarBelowAFolderWeLook();
        DetectionChecks.OneFolderThroughTwoDoors();
        LinuxIconChecks.WhereALinuxGameKeepsItsIcon();
        DetectionChecks.WhatAStoreManifestNames();
        RuntimeLibrariesChecks.WhatAGameLacks();
        LaunchWatchChecks.WhenAStartingGameIsGivenBack();
        RunningGameChecks.HowALinuxGameIsSeenRunning();
        SettingsDraftChecks.WhenADraftIsWaiting();
        RuntimeLibrariesChecks.WhatGoesBesideAGame();
        RuntimeLibrariesChecks.WhichCopiesMayBeUsed();
        DropdownChecks.OnlyTheProgramsOwnDropdown();
        DropdownChecks.RowsAreNeverRebuiltOnRefill();
        LoaderPickChecks.WhichLoaderIsUsed();
        LoaderPickChecks.NoLoaderHeldByTheWindow();
        LoaderPickChecks.WhatACardAnswerHolds();
        RuntimeLibrariesChecks.WhichRuntimeIsTooOld();
        RuntimeLibrariesChecks.WhatIsSaidOnce();
        RuntimeLibrariesChecks.WhichProfileServesAGame();
        RuntimeLibrariesChecks.HowALoaderIsTold();
        RuntimeLibrariesChecks.WhatStillStandsAfterwards();
        UnitySignatureChecks.WhatCountsAsSignedByUnity();
        UnitySignatureChecks.WhoIsUnity();
        EngineModulesChecks.WhatTheEngineTells();
        EngineModulesChecks.WhichReleasesFit();
        EngineModulesChecks.WhatUnitysIndexSays();
        EngineModulesChecks.HowUnitysPackageIsRead();
        UninstallChecks.WhereTheLoaderTreeIs();
        BenchChecks.APerfectAnswerPassesEveryCase();
        BenchKeyChecks.EveryBenchRequestCarriesTheKey();
        LineEndingChecks.OneFingerprintWhateverTheLineEndings();
        MonoBehaviourScriptsChecks.TheClassOfAMonoBehaviour();
        SceneTreeChecks.TheParentOfAnObject();
        InventoryReadingChecks.CodeLiterals();
        InventoryReadingChecks.LooseFilesAndZips();
        InventoryReadingChecks.Deciphering();
        UnitsChecks.FileOrder();
        UnitsChecks.Documents();
        UnitsChecks.Tables();
        UnitsChecks.Units();
        ExtractionQuestionsChecks.Record();
        ExtractionQuestionsChecks.Routing();
        ExtractionQuestionsChecks.Objects();
        ExtractionQuestionsChecks.Families();
        ExtractionStepsChecks.Transforms();
        ExtractionStepsChecks.Shaping();
        ExtractionStepsChecks.Holes();
        ExtractionStepsChecks.Selection();
        CodeFactsChecks.Reading();
        GameTokensChecks.Tokens();
        GameTokensChecks.Markup();
        GameTokensChecks.Variables();
        GameRecipesChecks.Recipes();
        GameRecipesChecks.Pieces();
        InventoryMemoryChecks.Grows();
        GameExtractionChecks.Keys();
        GameExtractionChecks.Writing();
        ColdFileChecks.Assembling();
        GameGlossaryChecks.Terms();
        QuestionLedgerChecks.Recording();
        PassGuardChecks.Owing();
        PassGuardChecks.Announcing();
        PassAskerChecks.Resuming();
        ColdChainAnswersChecks.Asking();
        ColdChainAnswersChecks.State();
        FamiliesChecks.Reading();
        FamiliesChecks.Step();
        PassModelChecks.Asking();
        DerivedLinesChecks.Deriving();
        LineQuestionChecks.Asking();
        GlossaryQuestionsChecks.Asking();
        MainPassChecks.Running();
        SmartActionCasesChecks.Cases();
        StructuredAskChecks.Asking();
        SmartActionRunnerChecks.Running();
        SmartSettingsChecks.Keeping();
        ClassShapesChecks.WhatUnitySerializes();
        GameTextAssetsChecks.WhatATextAssetIs();
        GameTextAssetsChecks.ReadFromFiles();
        GameTextAssetsChecks.ARefusalIsNamed();
        GameTextAssetsChecks.TheWalkKeepsTheFilesVersion();
        SilentCatchChecks.NothingSwallowed();

        Console.WriteLine();
        if (_failures == 0)
        {
            Console.WriteLine("All checks passed.");
            return 0;
        }

        Console.WriteLine($"{_failures} check(s) FAILED.");
        return 1;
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
