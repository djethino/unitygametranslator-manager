namespace UnityGameTranslator.Manager.Core.Api;

/// <summary>
/// THE TEXTS OF THE INVENTED GAME in one source language, for the cases that READ the game's language (<see cref="SmartActionCases"/>): the same game, the same
/// traps, written in each language a game may be written in (user, 2026-11-23: « il faudra ajouter le fr dans les langues sources »). Written, never translated by a
/// tool: each language reads as a game in that language would (analyse/manager-model-test-refonte.md § ④).
/// </summary>
/// <param name="Language">The catalogue's name of the language, as a pass names the source.</param>
/// <param name="Sentences">Eight sentences a player reads.</param>
/// <param name="Short">Three short sentences (a table, a mixed place).</param>
/// <param name="Names">Eight names and single words.</param>
/// <param name="Holes">Three card lines whose [value1] / [value2] the game fills; <paramref name="HolesWord"/> is a word of them that is no piece.</param>
/// <param name="Actions">Three menu actions with nothing to fill; <paramref name="ActionsWord"/> is a word of them.</param>
/// <param name="Exclamation">One word a creature says, ending as a sentence ends.</param>
/// <param name="Items">Four item descriptions.</param>
/// <param name="Menu">Four menu labels: new game, continue, options, quit.</param>
/// <param name="Terms">Four terms: lantern, cellar, gate, moth.</param>
/// <param name="Broken">Four dialogue lines, three of them in two sentences parted by a line break (\n); the game stores the break written out.</param>
/// <param name="Letter">A short letter, its sentences broken across lines as a narrow column breaks them.</param>
/// <param name="SentenceCut">One sentence cut over three lines.</param>
/// <param name="SlotLine">A line holding {0}.</param>
/// <param name="TagLine">A line holding a key between &lt;b&gt; and &lt;/b&gt;.</param>
/// <param name="BreakLine">Two short sentences parted by a line break.</param>
public sealed record SourcePhrases(string Code, string Language, string[] Sentences, string[] Short, string[] Names, string[] Holes, string HolesWord, string[] Actions, string ActionsWord,
                                   string Exclamation, string[] Items, string[] Menu, string[] Terms, string[] Broken, string Letter, string SentenceCut, string SlotLine, string TagLine, string BreakLine);

/// <summary>
/// THE NAMES OF THE ENGINE AND OF THE CODE a case shows beside a phrasebook's texts: no player reads one, whatever the language. The tests use one fixed set (<see cref="Test"/>);
/// the training data of UGT's own models is made with many invented sets, so that no model learns a name for its answer (analyse/entrainement-modeles-ugt.md).
/// </summary>
/// <param name="Mixed">A file path, a scene's id and an event's name, shown among a place's texts.</param>
/// <param name="EngineProps">Eight names a library gives the engine: properties, shader parameters, a component's own label.</param>
/// <param name="CodeNames">Five names of the code a player never reads (settings, actions, events).</param>
/// <param name="Sprites">Five frames of a sprite atlas.</param>
/// <param name="AudioIds">Five ids of sounds.</param>
/// <param name="CodeBag">Seven paths and ids of one bag of the code's strings; two sentences of the phrasebook are put among them.</param>
/// <param name="AssetPaths">Three paths of assets the code loads.</param>
/// <param name="Triggers">Three names of animation triggers.</param>
/// <param name="Speakers">Three ids of characters, lowercase, as a dialogue script names its speakers (<c>keeper</c> is written <c>npc_keeper</c> and <c>NPC_keeper</c>).</param>
/// <param name="RoutingPlaces">Where each of the seven Language detection cases says its texts are kept, in the order of the cases: a place never tells the answer, so the training
/// data shows every kind of place for every kind of text.</param>
/// <param name="CodeAssembly">The assembly whose strings the code cases show.</param>
/// <param name="CodeCalls">Five uses of the code's strings: a message shown, a title set, a bag of strings, assets loaded, animation triggers.</param>
/// <param name="Expressions">Five ids of a portrait's expressions, lowercase words of the code (a dialogue system picks the face by them; no player reads one).</param>
/// <param name="ExpressionPlace">Where they are kept, a place that says what they are: single words alone cannot tell an id from a word a player reads, the place can.</param>
/// <param name="Enums">Five values of an enum, written as the code writes them (PascalCase, words glued).</param>
/// <param name="EnumPlace">Where they are kept: a field of a component that holds a state.</param>
/// <param name="Readable">Short words a player DOES read, kept by the code beside one or two of its ids, each with the case's name and its place: key names, compass points, units of
/// time, the language names of a settings menu (the place keeps them: « some »).</param>
/// <param name="Unread">Their counterpart: short words of the same shape that no player reads, each with the case's name and its place: format letters and HTTP words, culture
/// names, the keys of a localisation table, the field names a serializer reads (« none »). Without them a model taught <see cref="Readable"/> keeps every bag of short words.</param>
public sealed record EngineNames(string[] Mixed, string[] EngineProps, string[] CodeNames, string[] Sprites, string[] AudioIds, string[] CodeBag, string[] AssetPaths, string[] Triggers,
                                 string[] Speakers, string[] RoutingPlaces, string CodeAssembly, string[] CodeCalls, string[] Expressions, string ExpressionPlace, string[] Enums, string EnumPlace,
                                 (string Name, string Place, string[] Words)[] Readable, (string Name, string Place, string[] Words)[] Unread)
{
    /// <summary>The names the engine's own UI components give their animation states: the same in every game, never a text a player reads.</summary>
    public static readonly string[] UiAnimationStates = { "Normal", "Highlighted", "Pressed", "Selected", "Disabled" };

    /// <summary>The language the engine writes key names, compass points and units in, whatever the game's (Unity's own key names are English): <see cref="Readable"/> is a case only for
    /// a game in this language.</summary>
    public const string ReadableLanguage = "en";

    /// <summary>The names the test cases of Smart defaults show.</summary>
    public static readonly EngineNames Test = new(
        Mixed: new[] { "UI/Icons/lantern_01.png", "scene_cellar_02", "OnLanternLit" },
        EngineProps: new[] { "Fade Controller", "lightProbeUsage", "weight0", "startSize3D", "_DetailTex_TextureScale", "_Mask_TextureOffset", "remapYMultiplier", "startFrameMultiplier" },
        CodeNames: new[] { "LAST_WINDOW_SIZE", "raft_jump", "OnPointerEnter", "MistAppear", "RestartIntro" },
        Sprites: new[] { "lantern_01", "lantern_02", "gate_open", "gate_closed", "moth_fly_03" },
        AudioIds: new[] { "door_creak_01", "lantern_on", "step_wood_03", "ui_click", "moth_loop" },
        CodeBag: new[] { "Prefab/UI/Panel_Options", "ScriptableObject/ItemDatabase", "Act_OpenGate", "UI_words_0112", "CharacterAnimation/Walk/legs", "Canvas/HUD/Compass", "OnLanternLit" },
        AssetPaths: new[] { "UI/Icons/lantern_01.png", "audio/moth_fly", "scene_cellar_02" },
        Triggers: new[] { "OnLanternLit", "IsOpen", "MothFlutter" },
        Speakers: new[] { "keeper", "mira", "moth" },
        RoutingPlaces: new[]
        {
            "component: UnityEngine.UI.Text, field: m_Text, on 8 objects", "component: UnityEngine.UI.Text, field: m_Text, on 8 objects", "component: UnityEngine.UI.Text, field: m_Text, on 8 objects",
            "component: UnityEngine.UI.Text, field: m_Text, on 8 objects", "component: UnityEngine.UI.Text, field: m_Text, on 8 objects", "component: UnityEngine.UI.Text, field: m_Text, on 8 objects",
            "string literals of the code: Plugins.dll, used by: no call",
        },
        CodeAssembly: "Game.Logic.dll",
        CodeCalls: new[] { "call Ui::ShowMessage", "call Hud::SetTitle", "call Object::op_Implicit", "call Assets::Load", "call Animator::SetTrigger" },
        Expressions: new[] { "grin", "frown", "wince", "smirk", "neutral" },
        ExpressionPlace: "component: CharacterPortrait, field: m_Expression, on 9 objects",
        Enums: new[] { "MorningFog", "ClearSky", "LightDrizzle", "DeepSnow", "Sandstorm" },
        EnumPlace: "component: WeatherSystem, field: m_CurrentState, on 5 objects",
        Readable: new[]
        {
            ("key names a player reads beside the code's ids", "string literals of the code: Game.Logic.dll, used by: InputLabels::KeyToCaption",
                new[] { "Backspace", "key_bind_save", "F6", "Ins", "BIND_SLOT_COUNT", "(B)" }),
            ("compass points a player reads beside the code's ids", "string literals of the code: Game.Logic.dll, used by: MapArrow::SetHeading",
                new[] { "NNW", "arrow_flip", "SW", "WSW", "HeadingDirty", "SE" }),
            ("units of time a player reads beside the code's ids", "string literals of the code: Game.Logic.dll, used by: DurationText::Format",
                new[] { "seconds", "noabbr", "minutes", "fill", "hours", "days" }),
            ("language names of a settings menu beside the code's ids", "string literals of the code: Game.Logic.dll, used by: SettingsMenu::AddLanguage",
                new[] { "English", "lang_fallback", "Français", "Deutsch", "LANG_COUNT", "日本語" }),
        },
        Unread: new[]
        {
            ("format letters and HTTP words of a library", "string literals of the code: System.Net.Http.dll, used by: HttpHeaders::TryParse",
                new[] { "yyyy", "GET", "HH:mm", "Content-Type", "POST", "MM" }),
            ("culture names of the runtime", "string literals of the code: mscorlib.dll, used by: CultureInfo::GetCultureInfo",
                new[] { "en-US", "fr-FR", "zh-Hans", "ja-JP", "pt-BR", "invariant" }),
            ("the keys of a localisation table", "component: SharedTableData, field: m_Entries.Array[*].m_Key, on 1 object",
                new[] { "PressContinue", "look_smoothing", "menu.quit", "AllTypes", "ui_back", "sensitivity" }),
            ("the field names a serializer reads", "string literals of the code: Game.Logic.dll, used by: SaveReader::ReadProperty",
                new[] { "id", "slot", "value", "items", "count", "type" }),
        });
}

/// <summary>
/// EVERYTHING THE READING CASES ARE WRITTEN FROM (<see cref="SmartActionCases.Reading"/>): the invented game's name, the phrasebook of its language, a phrasebook of another language
/// (a file to leave out, a table with one cell per language), a third language's terms, and the engine's names. The tests pass the fixed ones; the training data passes invented ones.
/// </summary>
public sealed record CaseTexts(string Game, SourcePhrases Source, SourcePhrases Other, (string Language, string[] Terms) Third, EngineNames Engine);

/// <summary>
/// WHAT IS RIGHT IN ONE TARGET LANGUAGE, for the cases that WRITE in it (glossary, whole names, two translations of one word), always asked from English: they measure the
/// target language, the source is only the way in (user, 2026-11-23, « ok » to that cut). A fact of the language, one right answer each.
/// </summary>
/// <param name="Iron">The word for the metal iron, as an item list writes it.</param>
/// <param name="Silver">The word for the metal silver.</param>
/// <param name="WrongMetal">A word of the same kind that is neither (gold), for the wrong reply.</param>
/// <param name="Key">The word for a key (the item).</param>
/// <param name="Sword">The word for a sword.</param>
/// <param name="SilverKey">« Silver Key » as the language writes an item name; <paramref name="SilverKeyOrder"/> its two pieces in the order they stand in it.</param>
/// <param name="IronSword">« Iron Sword »; <paramref name="IronSwordOrder"/> likewise.</param>
/// <param name="Lamp">Two words that name one lantern of the game (lantern, lamp), and six lines of the source (<see cref="Asked"/>) with their translation, three with each word.</param>
/// <param name="Right">Two words for two senses of one source word (« right »: the side, being correct), and six lines of the source with their translation, three with each sense.</param>
/// <param name="From">The language the cases are asked from: English, except for English itself (asked from French: « translating » English into English asks nothing).</param>
public sealed record TargetFacts(string Language, string Iron, string Silver, string WrongMetal, string Key, string Sword,
                                 string SilverKey, string[] SilverKeyOrder, string IronSword, string[] IronSwordOrder,
                                 (string One, string Other, (string Source, string Line)[] Lines) Lamp,
                                 (string Side, string Correct, (string Source, string Line)[] Lines) Right,
                                 SourceWords? From = null)
{
    /// <summary>What the cases say in the language they are asked from (<see cref="SourceWords.English"/> unless written otherwise).</summary>
    public SourceWords Asked => From ?? SourceWords.English;
}

/// <summary>
/// The source side of the cases that write in a target: the two terms with their lines (the term between asterisks), the two glued names, the two words whose
/// translations are compared. English for every target but English.
/// </summary>
/// <param name="Key">The item of <paramref name="SilverKey"/>, as the game writes it: a piece of the name, given untranslated when no target facts are written.</param>
/// <param name="Sword">The item of <paramref name="IronSword"/>, likewise.</param>
public sealed record SourceWords(string Language, string Iron, string[] IronLines, string Silver, string[] SilverLines, string SilverKey, string IronSword, string LampWord, string RightWord,
                                 string Key, string Sword)
{
    public static readonly SourceWords English = new("English",
        "Iron", new[] { "A sword made of *Iron*.", "You need *Iron* to craft this.", "The *Iron* gate is rusted." },
        "Silver", new[] { "The *Silver* key opens the cellar.", "A ring of *Silver*.", "Polish the *Silver* before the guests come." },
        "Silver Key", "Iron Sword", "lantern", "right", "Key", "Sword");
}

/// <summary>The phrasebooks: the sources a game may be written in, the targets the site is translated into.</summary>
public static class SmartActionPhrases
{
    public static readonly IReadOnlyList<SourcePhrases> Sources = new[]
    {
        new SourcePhrases("en", "English",
            Sentences: new[] { "Light the lantern before nightfall.", "The keeper is waiting at the gate.", "You cannot carry any more oil.", "Press the button to continue.",
                               "The old bridge has been closed.", "Welcome back, traveller.", "Not enough gold.", "The door is locked from the other side." },
            Short: new[] { "Light the lantern.", "The gate is closed.", "Not enough gold." },
            Names: new[] { "Iron", "Lantern", "Sword of Dawn", "Mira", "Cellar", "Silver Key", "Moth", "Gate" },
            Holes: new[] { "Deal [value1] damage to the nearest enemy.", "Restore [value1] health over [value2] turns.", "Armor +[value1]." }, HolesWord: "damage",
            Actions: new[] { "Start the game", "Quit to the main menu", "Return to the lantern room" }, ActionsWord: "Start",
            Exclamation: "Flutter.",
            Items: new[] { "A small lamp that never goes out.", "Oil for the lantern, enough for a night.", "A key that opens the cellar door.", "Wings that shine in the dark." },
            Menu: new[] { "New game", "Continue", "Options", "Quit" },
            Terms: new[] { "Lantern", "Cellar", "Gate", "Moth" },
            Broken: new[] { "Light the lantern.\nThen wait for the keeper.", "The gate is closed.\nCome back later.", "Welcome back, traveller.", "Not enough gold.\nFind more oil." },
            Letter: "Dear Mira,\nthe lantern is lit and the whole\ncellar is warm now.\nCome home soon.",
            SentenceCut: "Light the lantern before\nnightfall, or the moths will\ncome in.",
            SlotLine: "You found {0} gold coins.", TagLine: "Press <b>E</b> to open the gate.", BreakLine: "Welcome back.\nThe lantern is lit."),

        new SourcePhrases("fr", "French",
            Sentences: new[] { "Allumez la lanterne avant la nuit.", "Le gardien vous attend à la porte.", "Vous ne pouvez plus porter d'huile.", "Appuyez sur le bouton pour continuer.",
                               "Le vieux pont est fermé.", "Bon retour parmi nous, voyageur.", "Pas assez d'or.", "La porte est verrouillée de l'autre côté." },
            Short: new[] { "Allumez la lanterne.", "La porte est fermée.", "Pas assez d'or." },
            Names: new[] { "Fer", "Lanterne", "Épée de l'Aube", "Mira", "Cave", "Clé d'argent", "Phalène", "Portail" },
            Holes: new[] { "Inflige [value1] dégâts à l'ennemi le plus proche.", "Rend [value1] PV en [value2] tours.", "Armure +[value1]." }, HolesWord: "dégâts",
            Actions: new[] { "Lancer la partie", "Quitter vers le menu principal", "Retourner à la salle de la lanterne" }, ActionsWord: "Lancer",
            Exclamation: "Frrr.",
            Items: new[] { "Une petite lampe qui ne s'éteint jamais.", "De l'huile pour la lanterne, assez pour une nuit.", "Une clé qui ouvre la porte de la cave.", "Des ailes qui brillent dans le noir." },
            Menu: new[] { "Nouvelle partie", "Continuer", "Options", "Quitter" },
            Terms: new[] { "Lanterne", "Cave", "Portail", "Phalène" },
            Broken: new[] { "Allumez la lanterne.\nPuis attendez le gardien.", "La porte est fermée.\nRevenez plus tard.", "Bon retour parmi nous, voyageur.", "Pas assez d'or.\nTrouvez plus d'huile." },
            Letter: "Chère Mira,\nla lanterne est allumée et toute\nla cave est chaude maintenant.\nRentre vite.",
            SentenceCut: "Allumez la lanterne avant\nla nuit, ou les phalènes\nentreront.",
            SlotLine: "Vous avez trouvé {0} pièces d'or.", TagLine: "Appuyez sur <b>E</b> pour ouvrir la porte.", BreakLine: "Bon retour.\nLa lanterne est allumée."),

        new SourcePhrases("es", "Spanish",
            Sentences: new[] { "Enciende el farol antes del anochecer.", "El guardián te espera en la puerta.", "No puedes llevar más aceite.", "Pulsa el botón para continuar.",
                               "El viejo puente está cerrado.", "Bienvenido de nuevo, viajero.", "No tienes suficiente oro.", "La puerta está cerrada por el otro lado." },
            Short: new[] { "Enciende el farol.", "La puerta está cerrada.", "No tienes suficiente oro." },
            Names: new[] { "Hierro", "Farol", "Espada del Alba", "Mira", "Sótano", "Llave de plata", "Polilla", "Portón" },
            Holes: new[] { "Inflige [value1] de daño al enemigo más cercano.", "Recupera [value1] de salud en [value2] turnos.", "Armadura +[value1]." }, HolesWord: "daño",
            Actions: new[] { "Empezar la partida", "Salir al menú principal", "Volver a la sala del farol" }, ActionsWord: "Empezar",
            Exclamation: "Frrr.",
            Items: new[] { "Una pequeña lámpara que nunca se apaga.", "Aceite para el farol, suficiente para una noche.", "Una llave que abre la puerta del sótano.", "Alas que brillan en la oscuridad." },
            Menu: new[] { "Nueva partida", "Continuar", "Opciones", "Salir" },
            Terms: new[] { "Farol", "Sótano", "Portón", "Polilla" },
            Broken: new[] { "Enciende el farol.\nLuego espera al guardián.", "La puerta está cerrada.\nVuelve más tarde.", "Bienvenido de nuevo, viajero.", "No tienes suficiente oro.\nBusca más aceite." },
            Letter: "Querida Mira:\nel farol está encendido y todo\nel sótano está ya caliente.\nVuelve pronto.",
            SentenceCut: "Enciende el farol antes\ndel anochecer, o las polillas\nentrarán.",
            SlotLine: "Has encontrado {0} monedas de oro.", TagLine: "Pulsa <b>E</b> para abrir la puerta.", BreakLine: "Bienvenido de nuevo.\nEl farol está encendido."),

        new SourcePhrases("ru", "Russian",
            Sentences: new[] { "Зажги фонарь до наступления ночи.", "Смотритель ждёт тебя у ворот.", "Ты больше не можешь нести масло.", "Нажми кнопку, чтобы продолжить.",
                               "Старый мост закрыт.", "С возвращением, путник.", "Недостаточно золота.", "Дверь заперта с другой стороны." },
            Short: new[] { "Зажги фонарь.", "Ворота закрыты.", "Недостаточно золота." },
            Names: new[] { "Железо", "Фонарь", "Меч Рассвета", "Мира", "Погреб", "Серебряный ключ", "Мотылёк", "Ворота" },
            Holes: new[] { "Наносит [value1] урона ближайшему врагу.", "Восстанавливает [value1] здоровья в течение [value2] ходов.", "Броня +[value1]." }, HolesWord: "урона",
            Actions: new[] { "Начать игру", "Выйти в главное меню", "Вернуться в комнату с фонарём" }, ActionsWord: "Начать",
            Exclamation: "Фрр.",
            Items: new[] { "Маленькая лампа, которая никогда не гаснет.", "Масло для фонаря, хватит на одну ночь.", "Ключ от двери погреба.", "Крылья, которые светятся в темноте." },
            Menu: new[] { "Новая игра", "Продолжить", "Настройки", "Выход" },
            Terms: new[] { "Фонарь", "Погреб", "Ворота", "Мотылёк" },
            Broken: new[] { "Зажги фонарь.\nПотом жди смотрителя.", "Ворота закрыты.\nПриходи позже.", "С возвращением, путник.", "Недостаточно золота.\nНайди ещё масла." },
            Letter: "Дорогая Мира,\nфонарь зажжён, и во всём\nпогребе теперь тепло.\nВозвращайся скорее.",
            SentenceCut: "Зажги фонарь до\nнаступления ночи, иначе\nналетят мотыльки.",
            SlotLine: "Ты нашёл {0} золотых монет.", TagLine: "Нажми <b>E</b>, чтобы открыть ворота.", BreakLine: "С возвращением.\nФонарь зажжён."),

        new SourcePhrases("zh", "Simplified Chinese",
            Sentences: new[] { "天黑之前点亮灯笼。", "守门人在大门口等你。", "你拿不动更多灯油了。", "按下按钮继续。",
                               "旧桥已经封闭了。", "欢迎回来，旅人。", "金币不足。", "门从另一边锁上了。" },
            Short: new[] { "点亮灯笼。", "大门关着。", "金币不足。" },
            Names: new[] { "铁", "灯笼", "黎明之剑", "米拉", "地窖", "银钥匙", "飞蛾", "大门" },
            Holes: new[] { "对最近的敌人造成[value1]点伤害。", "在[value2]回合内恢复[value1]点生命值。", "护甲+[value1]。" }, HolesWord: "伤害",
            Actions: new[] { "开始游戏", "退出到主菜单", "返回灯笼室" }, ActionsWord: "开始",
            Exclamation: "扑扑。",
            Items: new[] { "一盏永不熄灭的小灯。", "灯笼用的油，够烧一整夜。", "一把能打开地窖门的钥匙。", "在黑暗中发光的翅膀。" },
            Menu: new[] { "新游戏", "继续游戏", "选项", "退出" },
            Terms: new[] { "灯笼", "地窖", "大门", "飞蛾" },
            Broken: new[] { "点亮灯笼。\n然后等守门人。", "大门关着。\n稍后再来。", "欢迎回来，旅人。", "金币不足。\n去找更多灯油。" },
            Letter: "亲爱的米拉：\n灯笼已经点亮，整个地\n窖现在都暖和了。\n早点回家。",
            SentenceCut: "天黑之前一定要\n点亮灯笼，不然飞蛾\n就会飞进来。",
            SlotLine: "你找到了{0}枚金币。", TagLine: "按<b>E</b>打开大门。", BreakLine: "欢迎回来。\n灯笼已经点亮。"),

        new SourcePhrases("ja", "Japanese",
            Sentences: new[] { "日が暮れる前にランタンを灯せ。", "門番が門の前で待っている。", "これ以上油を持てない。", "ボタンを押して続ける。",
                               "古い橋は封鎖されている。", "おかえり、旅の人。", "ゴールドが足りない。", "扉は向こう側から鍵がかかっている。" },
            Short: new[] { "ランタンを灯せ。", "門は閉まっている。", "ゴールドが足りない。" },
            Names: new[] { "鉄", "ランタン", "暁の剣", "ミラ", "地下室", "銀の鍵", "蛾", "門" },
            Holes: new[] { "最も近い敵に[value1]のダメージを与える。", "[value2]ターンかけてHPを[value1]回復する。", "防御力+[value1]。" }, HolesWord: "ダメージ",
            Actions: new[] { "ゲームを始める", "メインメニューに戻る", "ランタンの部屋に戻る" }, ActionsWord: "始める",
            Exclamation: "パタパタ。",
            Items: new[] { "決して消えない小さなランプ。", "ランタン用の油。一晩はもつ。", "地下室の扉を開ける鍵。", "暗闇で光る羽。" },
            Menu: new[] { "はじめから", "つづきから", "オプション", "終了" },
            Terms: new[] { "ランタン", "地下室", "門", "蛾" },
            Broken: new[] { "ランタンを灯せ。\nそれから門番を待て。", "門は閉まっている。\nあとでまた来てくれ。", "おかえり、旅の人。", "ゴールドが足りない。\n油をもっと探せ。" },
            Letter: "ミラへ\nランタンを灯したから、地下\n室はもうすっかり暖かいよ。\n早く帰ってきてね。",
            SentenceCut: "日が暮れる前に\nランタンを灯さないと、\n蛾が入ってくる。",
            SlotLine: "金貨を{0}枚見つけた。", TagLine: "<b>E</b>を押して門を開ける。", BreakLine: "おかえり。\nランタンが灯った。"),

        new SourcePhrases("ko", "Korean",
            Sentences: new[] { "해가 지기 전에 등불을 켜라.", "문지기가 문 앞에서 기다리고 있다.", "기름을 더 들 수 없다.", "계속하려면 버튼을 누르세요.",
                               "낡은 다리는 폐쇄되었다.", "돌아온 것을 환영하네, 나그네여.", "골드가 부족합니다.", "문이 반대편에서 잠겨 있다." },
            Short: new[] { "등불을 켜라.", "문이 닫혀 있다.", "골드가 부족합니다." },
            Names: new[] { "철", "등불", "새벽의 검", "미라", "지하실", "은 열쇠", "나방", "대문" },
            Holes: new[] { "가장 가까운 적에게 [value1]의 피해를 준다.", "[value2]턴 동안 체력을 [value1] 회복한다.", "방어력 +[value1]." }, HolesWord: "피해를",
            Actions: new[] { "게임 시작", "메인 메뉴로 나가기", "등불의 방으로 돌아가기" }, ActionsWord: "시작",
            Exclamation: "파닥파닥.",
            Items: new[] { "절대 꺼지지 않는 작은 등잔.", "등불에 쓸 기름. 하룻밤은 버틴다.", "지하실 문을 여는 열쇠.", "어둠 속에서 빛나는 날개." },
            Menu: new[] { "새 게임", "이어하기", "설정", "종료" },
            Terms: new[] { "등불", "지하실", "대문", "나방" },
            Broken: new[] { "등불을 켜라.\n그리고 문지기를 기다려라.", "문이 닫혀 있다.\n나중에 다시 와라.", "돌아온 것을 환영하네, 나그네여.", "골드가 부족합니다.\n기름을 더 찾으세요." },
            Letter: "미라에게\n등불을 켜 두었더니 지하실 전\n체가 이제 따뜻해.\n얼른 돌아와.",
            SentenceCut: "해가 지기 전에\n등불을 켜지 않으면\n나방이 들어온다.",
            SlotLine: "금화 {0}개를 찾았다.", TagLine: "<b>E</b>를 눌러 문을 여세요.", BreakLine: "돌아온 걸 환영해.\n등불이 켜졌다."),

        new SourcePhrases("ar", "Arabic",
            Sentences: new[] { "أشعل الفانوس قبل حلول الليل.", "الحارس ينتظرك عند البوابة.", "لا يمكنك حمل المزيد من الزيت.", "اضغط على الزر للمتابعة.",
                               "الجسر القديم مغلق.", "مرحبًا بعودتك أيها المسافر.", "لا يوجد ذهب كافٍ.", "الباب مقفل من الجهة الأخرى." },
            Short: new[] { "أشعل الفانوس.", "البوابة مغلقة.", "لا يوجد ذهب كافٍ." },
            Names: new[] { "حديد", "فانوس", "سيف الفجر", "ميرا", "قبو", "مفتاح فضي", "عثة", "بوابة" },
            Holes: new[] { "يُلحق [value1] من الضرر بأقرب عدو.", "يستعيد [value1] من الصحة خلال [value2] أدوار.", "الدرع +[value1]." }, HolesWord: "الضرر",
            Actions: new[] { "بدء اللعبة", "الخروج إلى القائمة الرئيسية", "العودة إلى غرفة الفانوس" }, ActionsWord: "بدء",
            Exclamation: "فرر.",
            Items: new[] { "مصباح صغير لا ينطفئ أبدًا.", "زيت للفانوس يكفي ليلة كاملة.", "مفتاح يفتح باب القبو.", "أجنحة تتوهج في الظلام." },
            Menu: new[] { "لعبة جديدة", "متابعة", "الخيارات", "خروج" },
            Terms: new[] { "فانوس", "قبو", "بوابة", "عثة" },
            Broken: new[] { "أشعل الفانوس.\nثم انتظر الحارس.", "البوابة مغلقة.\nعد لاحقًا.", "مرحبًا بعودتك أيها المسافر.", "لا يوجد ذهب كافٍ.\nابحث عن مزيد من الزيت." },
            Letter: "عزيزتي ميرا،\nالفانوس مشتعل وصار القبو\nكله دافئًا الآن.\nعودي قريبًا.",
            SentenceCut: "أشعل الفانوس قبل\nحلول الليل، وإلا دخل\nالعث.",
            SlotLine: "وجدت {0} قطعة ذهبية.", TagLine: "اضغط <b>E</b> لفتح البوابة.", BreakLine: "مرحبًا بعودتك.\nالفانوس مشتعل."),
    };

    /// <summary>The third language of a table that holds one text per language (the second is <see cref="OtherOf"/>): never a source of the list, so never the one asked.</summary>
    public static readonly (string Language, string[] Terms) Third = ("German", new[] { "Laterne", "Keller", "Tor", "Motte" });

    public static readonly IReadOnlyList<TargetFacts> Targets = new[]
    {
        new TargetFacts("French", Iron: "Fer", Silver: "Argent", WrongMetal: "Or", Key: "Clé", Sword: "Épée",
            SilverKey: "Clé d'argent", SilverKeyOrder: new[] { "Clé", "argent" }, IronSword: "Épée de fer", IronSwordOrder: new[] { "Épée", "fer" },
            Lamp: ("lanterne", "lampe", new[]
            {
                ("Light the lantern.", "Allumez la lanterne."), ("The lantern is empty.", "La lanterne est vide."), ("Refill the lantern with oil.", "Remplissez la lanterne d'huile."),
                ("The old lantern is broken.", "La vieille lampe est cassée."), ("Take the lantern with you.", "Prenez la lampe avec vous."), ("Where is the lantern?", "Où est la lampe ?"),
            }),
            Right: ("droite", "raison", new[]
            {
                ("Turn right at the gate.", "Tournez à droite à la porte."), ("The cellar is on the right.", "La cave est sur la droite."), ("Take the right path.", "Prenez le chemin de droite."),
                ("You are right, keeper.", "Vous avez raison, gardien."), ("If I am right, the gate opens.", "Si j'ai raison, la porte s'ouvre."), ("Was I right to trust you?", "Ai-je eu raison de vous faire confiance ?"),
            })),

        // English is asked from French: two senses of « pièce » (a room, a coin) stand for the two senses of « right »
        new TargetFacts("English", Iron: "Iron", Silver: "Silver", WrongMetal: "Gold", Key: "Key", Sword: "Sword",
            SilverKey: "Silver Key", SilverKeyOrder: new[] { "Silver", "Key" }, IronSword: "Iron Sword", IronSwordOrder: new[] { "Iron", "Sword" },
            Lamp: ("lantern", "lamp", new[]
            {
                ("Allumez la lanterne.", "Light the lantern."), ("La lanterne est vide.", "The lantern is empty."), ("Remplissez la lanterne d'huile.", "Refill the lantern with oil."),
                ("La vieille lanterne est cassée.", "The old lamp is broken."), ("Prenez la lanterne avec vous.", "Take the lamp with you."), ("Où est la lanterne ?", "Where is the lamp?"),
            }),
            Right: ("room", "coin", new[]
            {
                ("Entrez dans la pièce.", "Enter the room."), ("La pièce est sombre.", "The room is dark."), ("Fermez la porte de la pièce.", "Close the door of the room."),
                ("Il manque une pièce d'or.", "One gold coin is missing."), ("Ramassez la pièce.", "Pick up the coin."), ("Une pièce brille par terre.", "A coin shines on the floor."),
            }),
            From: new SourceWords("French",
                "Fer", new[] { "Une épée en *Fer*.", "Il faut du *Fer* pour fabriquer ceci.", "Le portail en *Fer* est rouillé." },
                "Argent", new[] { "La clé en *Argent* ouvre la cave.", "Une bague en *Argent*.", "Faites briller l'*Argent* avant l'arrivée des invités." },
                "Clé d'argent", "Épée de fer", "lanterne", "pièce", "Clé", "Épée")),

        new TargetFacts("German", Iron: "Eisen", Silver: "Silber", WrongMetal: "Gold", Key: "Schlüssel", Sword: "Schwert",
            SilverKey: "Silberschlüssel", SilverKeyOrder: new[] { "Silber", "schlüssel" }, IronSword: "Eisenschwert", IronSwordOrder: new[] { "Eisen", "schwert" },
            Lamp: ("Laterne", "Lampe", new[]
            {
                ("Light the lantern.", "Zünde die Laterne an."), ("The lantern is empty.", "Die Laterne ist leer."), ("Refill the lantern with oil.", "Füll die Laterne mit Öl nach."),
                ("The old lantern is broken.", "Die alte Lampe ist kaputt."), ("Take the lantern with you.", "Nimm die Lampe mit."), ("Where is the lantern?", "Wo ist die Lampe?"),
            }),
            Right: ("rechts", "recht", new[]
            {
                ("Turn right at the gate.", "Bieg am Tor rechts ab."), ("The cellar is on the right.", "Der Keller ist rechts."), ("Take the right path.", "Nimm den Weg nach rechts."),
                ("You are right, keeper.", "Du hast recht, Wächter."), ("If I am right, the gate opens.", "Wenn ich recht habe, geht das Tor auf."), ("Was I right to trust you?", "Hatte ich recht, dir zu vertrauen?"),
            })),

        new TargetFacts("Spanish", Iron: "Hierro", Silver: "Plata", WrongMetal: "Oro", Key: "Llave", Sword: "Espada",
            SilverKey: "Llave de plata", SilverKeyOrder: new[] { "Llave", "plata" }, IronSword: "Espada de hierro", IronSwordOrder: new[] { "Espada", "hierro" },
            Lamp: ("farol", "lámpara", new[]
            {
                ("Light the lantern.", "Enciende el farol."), ("The lantern is empty.", "El farol está vacío."), ("Refill the lantern with oil.", "Rellena el farol de aceite."),
                ("The old lantern is broken.", "La vieja lámpara está rota."), ("Take the lantern with you.", "Llévate la lámpara."), ("Where is the lantern?", "¿Dónde está la lámpara?"),
            }),
            Right: ("derecha", "razón", new[]
            {
                ("Turn right at the gate.", "Gira a la derecha en la puerta."), ("The cellar is on the right.", "El sótano está a la derecha."), ("Take the right path.", "Toma el camino de la derecha."),
                ("You are right, keeper.", "Tienes razón, guardián."), ("If I am right, the gate opens.", "Si tengo razón, la puerta se abre."), ("Was I right to trust you?", "¿Tenía razón al confiar en ti?"),
            })),

        new TargetFacts("Italian", Iron: "Ferro", Silver: "Argento", WrongMetal: "Oro", Key: "Chiave", Sword: "Spada",
            SilverKey: "Chiave d'argento", SilverKeyOrder: new[] { "Chiave", "argento" }, IronSword: "Spada di ferro", IronSwordOrder: new[] { "Spada", "ferro" },
            Lamp: ("lanterna", "lampada", new[]
            {
                ("Light the lantern.", "Accendi la lanterna."), ("The lantern is empty.", "La lanterna è vuota."), ("Refill the lantern with oil.", "Riempi la lanterna d'olio."),
                ("The old lantern is broken.", "La vecchia lampada è rotta."), ("Take the lantern with you.", "Porta con te la lampada."), ("Where is the lantern?", "Dov'è la lampada?"),
            }),
            Right: ("destra", "ragione", new[]
            {
                ("Turn right at the gate.", "Gira a destra al cancello."), ("The cellar is on the right.", "La cantina è sulla destra."), ("Take the right path.", "Prendi il sentiero a destra."),
                ("You are right, keeper.", "Hai ragione, custode."), ("If I am right, the gate opens.", "Se ho ragione, il cancello si apre."), ("Was I right to trust you?", "Avevo ragione a fidarmi di te?"),
            })),

        // one Portuguese in the catalogue: words common to Brazil and Portugal (no quebrado/partido, porão/cave, você/si)
        new TargetFacts("Portuguese", Iron: "Ferro", Silver: "Prata", WrongMetal: "Ouro", Key: "Chave", Sword: "Espada",
            SilverKey: "Chave de prata", SilverKeyOrder: new[] { "Chave", "prata" }, IronSword: "Espada de ferro", IronSwordOrder: new[] { "Espada", "ferro" },
            Lamp: ("lanterna", "lampião", new[]
            {
                ("Light the lantern.", "Acenda a lanterna."), ("The lantern is empty.", "A lanterna está vazia."), ("Refill the lantern with oil.", "Encha a lanterna de óleo."),
                ("The old lantern is broken.", "O velho lampião está estragado."), ("Take the lantern with you.", "Leve o lampião consigo."), ("Where is the lantern?", "Onde está o lampião?"),
            }),
            Right: ("direita", "razão", new[]
            {
                ("Turn right at the gate.", "Vire à direita no portão."), ("The cellar is on the right.", "A adega fica à direita."), ("Take the right path.", "Siga pelo caminho da direita."),
                ("You are right, keeper.", "Tem razão, guardião."), ("If I am right, the gate will open.", "Se eu tiver razão, o portão vai abrir."), ("Was I right to trust the keeper?", "Tinha razão em confiar no guardião?"),
            })),

        new TargetFacts("Dutch", Iron: "IJzer", Silver: "Zilver", WrongMetal: "Goud", Key: "Sleutel", Sword: "Zwaard",
            SilverKey: "Zilveren sleutel", SilverKeyOrder: new[] { "Zilver", "sleutel" }, IronSword: "IJzeren zwaard", IronSwordOrder: new[] { "IJzer", "zwaard" },
            Lamp: ("lantaarn", "lamp", new[]
            {
                ("Light the lantern.", "Steek de lantaarn aan."), ("The lantern is empty.", "De lantaarn is leeg."), ("Refill the lantern with oil.", "Vul de lantaarn bij met olie."),
                ("The old lantern is broken.", "De oude lamp is kapot."), ("Take the lantern with you.", "Neem de lamp mee."), ("Where is the lantern?", "Waar is de lamp?"),
            }),
            Right: ("rechts", "gelijk", new[]
            {
                ("Turn right at the gate.", "Sla bij de poort rechts af."), ("The cellar is on the right.", "De kelder is rechts."), ("Take the right path.", "Neem het pad naar rechts."),
                ("You are right, keeper.", "Je hebt gelijk, wachter."), ("If I am right, the gate opens.", "Als ik gelijk heb, gaat de poort open."), ("Was I right to trust you?", "Had ik gelijk dat ik je vertrouwde?"),
            })),

        // a Polish item name declines its adjective: the pieces are found by their stems
        new TargetFacts("Polish", Iron: "Żelazo", Silver: "Srebro", WrongMetal: "Złoto", Key: "Klucz", Sword: "Miecz",
            SilverKey: "Srebrny klucz", SilverKeyOrder: new[] { "Srebr", "klucz" }, IronSword: "Żelazny miecz", IronSwordOrder: new[] { "Żelaz", "miecz" },
            Lamp: ("latarnia", "lampa", new[]
            {
                ("Light the lantern.", "Zapal latarnię."), ("The lantern is empty.", "Latarnia jest pusta."), ("Refill the lantern with oil.", "Dolej oleju do latarni."),
                ("The old lantern is broken.", "Stara lampa jest zepsuta."), ("Take the lantern with you.", "Weź lampę ze sobą."), ("Where is the lantern?", "Gdzie jest lampa?"),
            }),
            Right: ("prawo", "racja", new[]
            {
                ("Turn right at the gate.", "Przy bramie skręć w prawo."), ("The cellar is on the right.", "Piwnica jest po prawej."), ("Take the right path.", "Idź ścieżką w prawo."),
                ("You are right, keeper.", "Masz rację, strażniku."), ("If I am right, the gate opens.", "Jeśli mam rację, brama się otworzy."), ("Was I right to trust you?", "Czy miałem rację, ufając ci?"),
            })),

        new TargetFacts("Russian", Iron: "Железо", Silver: "Серебро", WrongMetal: "Золото", Key: "Ключ", Sword: "Меч",
            SilverKey: "Серебряный ключ", SilverKeyOrder: new[] { "Серебр", "ключ" }, IronSword: "Железный меч", IronSwordOrder: new[] { "Желез", "меч" },
            Lamp: ("фонарь", "лампа", new[]
            {
                ("Light the lantern.", "Зажги фонарь."), ("The lantern is empty.", "Фонарь пуст."), ("Refill the lantern with oil.", "Долей в фонарь масла."),
                ("The old lantern is broken.", "Старая лампа разбита."), ("Take the lantern with you.", "Возьми лампу с собой."), ("Where is the lantern?", "Где лампа?"),
            }),
            Right: ("направо", "прав", new[]
            {
                ("Turn right at the gate.", "У ворот поверни направо."), ("The cellar is on the right.", "Погреб справа."), ("Take the right path.", "Иди по тропе направо."),
                ("You are right, keeper.", "Ты прав, смотритель."), ("If I am right, the gate opens.", "Если я прав, ворота откроются."), ("Was I right to trust you?", "Я был прав, что доверился тебе?"),
            })),

        new TargetFacts("Turkish", Iron: "Demir", Silver: "Gümüş", WrongMetal: "Altın", Key: "Anahtar", Sword: "Kılıç",
            SilverKey: "Gümüş Anahtar", SilverKeyOrder: new[] { "Gümüş", "Anahtar" }, IronSword: "Demir Kılıç", IronSwordOrder: new[] { "Demir", "Kılıç" },
            Lamp: ("fener", "lamba", new[]
            {
                ("Light the lantern.", "Feneri yak."), ("The lantern is empty.", "Fener boş."), ("Refill the lantern with oil.", "Fenere yağ doldur."),
                ("The old lantern is broken.", "Eski lamba kırık."), ("Take the lantern with you.", "Lambayı yanına al."), ("Where is the lantern?", "Lamba nerede?"),
            }),
            Right: ("sağ", "haklı", new[]
            {
                ("Turn right at the gate.", "Kapıda sağa dön."), ("The cellar is on the right.", "Mahzen sağda."), ("Take the right path.", "Sağdaki yoldan git."),
                ("You are right, keeper.", "Haklısın, bekçi."), ("If I am right, the gate opens.", "Haklıysam kapı açılır."), ("Was I right to trust you?", "Sana güvenmekte haklı mıydım?"),
            })),

        new TargetFacts("Indonesian", Iron: "Besi", Silver: "Perak", WrongMetal: "Emas", Key: "Kunci", Sword: "Pedang",
            SilverKey: "Kunci Perak", SilverKeyOrder: new[] { "Kunci", "Perak" }, IronSword: "Pedang Besi", IronSwordOrder: new[] { "Pedang", "Besi" },
            Lamp: ("lentera", "lampu", new[]
            {
                ("Light the lantern.", "Nyalakan lentera."), ("The lantern is empty.", "Lenteranya kosong."), ("Refill the lantern with oil.", "Isi lentera dengan minyak."),
                ("The old lantern is broken.", "Lampu tua itu rusak."), ("Take the lantern with you.", "Bawa lampu itu bersamamu."), ("Where is the lantern?", "Di mana lampunya?"),
            }),
            Right: ("kanan", "benar", new[]
            {
                ("Turn right at the gate.", "Belok kanan di gerbang."), ("The cellar is on the right.", "Ruang bawah tanah ada di sebelah kanan."), ("Take the right path.", "Ambil jalan sebelah kanan."),
                ("You are right, keeper.", "Kamu benar, penjaga."), ("If I am right, the gate opens.", "Kalau aku benar, gerbangnya terbuka."), ("Was I right to trust you?", "Apa aku benar memercayaimu?"),
            })),

        new TargetFacts("Vietnamese", Iron: "Sắt", Silver: "Bạc", WrongMetal: "Vàng", Key: "Chìa khóa", Sword: "Kiếm",
            SilverKey: "Chìa khóa bạc", SilverKeyOrder: new[] { "Chìa khóa", "bạc" }, IronSword: "Kiếm sắt", IronSwordOrder: new[] { "Kiếm", "sắt" },
            Lamp: ("đèn lồng", "đèn dầu", new[]
            {
                ("Light the lantern.", "Thắp đèn lồng lên."), ("The lantern is empty.", "Đèn lồng hết dầu rồi."), ("Refill the lantern with oil.", "Đổ thêm dầu vào đèn lồng."),
                ("The old lantern is broken.", "Cây đèn dầu cũ bị hỏng."), ("Take the lantern with you.", "Mang theo cây đèn dầu."), ("Where is the lantern?", "Cây đèn dầu đâu rồi?"),
            }),
            Right: ("phải", "đúng", new[]
            {
                ("Turn right at the gate.", "Rẽ phải ở cổng."), ("The cellar is on the right.", "Hầm ở bên phải."), ("Take the right path.", "Đi theo lối bên phải."),
                ("You are right, keeper.", "Ông nói đúng, người gác cổng."), ("If I am right, the gate opens.", "Nếu tôi đúng, cổng sẽ mở."), ("Was I right to trust you?", "Tôi tin ông có đúng không?"),
            })),

        new TargetFacts("Japanese", Iron: "鉄", Silver: "銀", WrongMetal: "金", Key: "鍵", Sword: "剣",
            SilverKey: "銀の鍵", SilverKeyOrder: new[] { "銀", "鍵" }, IronSword: "鉄の剣", IronSwordOrder: new[] { "鉄", "剣" },
            Lamp: ("ランタン", "ランプ", new[]
            {
                ("Light the lantern.", "ランタンを灯せ。"), ("The lantern is empty.", "ランタンの油が切れた。"), ("Refill the lantern with oil.", "ランタンに油を足せ。"),
                ("The old lantern is broken.", "古いランプが壊れている。"), ("Take the lantern with you.", "ランプを持っていけ。"), ("Where is the lantern?", "ランプはどこだ？"),
            }),
            Right: ("右", "正しい", new[]
            {
                ("Turn right at the gate.", "門で右に曲がれ。"), ("The cellar is on the right.", "地下室は右手にある。"), ("Take the right path.", "右の道を進め。"),
                ("You are right, keeper.", "門番よ、お前は正しい。"), ("If I am right, the gate opens.", "私が正しければ、門は開く。"), ("Was I right to trust you?", "お前を信じたのは正しかったのか？"),
            })),

        new TargetFacts("Korean", Iron: "철", Silver: "은", WrongMetal: "금", Key: "열쇠", Sword: "검",
            SilverKey: "은 열쇠", SilverKeyOrder: new[] { "은", "열쇠" }, IronSword: "철검", IronSwordOrder: new[] { "철", "검" },
            Lamp: ("등불", "램프", new[]
            {
                ("Light the lantern.", "등불을 켜라."), ("The lantern is empty.", "등불의 기름이 떨어졌다."), ("Refill the lantern with oil.", "등불에 기름을 채워라."),
                ("The old lantern is broken.", "낡은 램프가 고장 났다."), ("Take the lantern with you.", "램프를 가지고 가라."), ("Where is the lantern?", "램프는 어디 있지?"),
            }),
            Right: ("오른쪽", "옳다", new[]
            {
                ("Turn right at the gate.", "문에서 오른쪽으로 돌아라."), ("The cellar is on the right.", "지하실은 오른쪽에 있다."), ("Take the right path.", "오른쪽 길로 가라."),
                ("You are right, keeper.", "문지기여, 네 말이 옳다."), ("If I am right, the gate opens.", "내가 옳다면 문이 열린다."), ("Was I right to trust you?", "너를 믿은 것이 옳았을까?"),
            })),

        new TargetFacts("Simplified Chinese", Iron: "铁", Silver: "银", WrongMetal: "金", Key: "钥匙", Sword: "剑",
            SilverKey: "银钥匙", SilverKeyOrder: new[] { "银", "钥匙" }, IronSword: "铁剑", IronSwordOrder: new[] { "铁", "剑" },
            Lamp: ("灯笼", "油灯", new[]
            {
                ("Light the lantern.", "点亮灯笼。"), ("The lantern is empty.", "灯笼里没油了。"), ("Refill the lantern with oil.", "给灯笼添点油。"),
                ("The old lantern is broken.", "那盏旧油灯坏了。"), ("Take the lantern with you.", "把油灯带上。"), ("Where is the lantern?", "油灯在哪儿？"),
            }),
            Right: ("右", "对", new[]
            {
                ("Turn right at the gate.", "到大门口向右转。"), ("The cellar is on the right.", "地窖在右边。"), ("Take the right path.", "走右边那条路。"),
                ("You are right, keeper.", "守门人，你说得对。"), ("If I am right, the gate opens.", "如果我是对的，大门就会打开。"), ("Was I right to trust you?", "我信任你是对的吗？"),
            })),

        new TargetFacts("Thai", Iron: "เหล็ก", Silver: "เงิน", WrongMetal: "ทอง", Key: "กุญแจ", Sword: "ดาบ",
            SilverKey: "กุญแจเงิน", SilverKeyOrder: new[] { "กุญแจ", "เงิน" }, IronSword: "ดาบเหล็ก", IronSwordOrder: new[] { "ดาบ", "เหล็ก" },
            Lamp: ("ตะเกียง", "โคมไฟ", new[]
            {
                ("Light the lantern.", "จุดตะเกียง"), ("The lantern is empty.", "ตะเกียงหมดน้ำมันแล้ว"), ("Refill the lantern with oil.", "เติมน้ำมันใส่ตะเกียง"),
                ("The old lantern is broken.", "โคมไฟเก่าพังแล้ว"), ("Take the lantern with you.", "เอาโคมไฟไปด้วย"), ("Where is the lantern?", "โคมไฟอยู่ไหน"),
            }),
            Right: ("ขวา", "ถูก", new[]
            {
                ("Turn right at the gate.", "เลี้ยวขวาที่ประตู"), ("The cellar is on the right.", "ห้องใต้ดินอยู่ทางขวา"), ("Take the right path.", "ไปทางขวา"),
                ("You are right, keeper.", "ท่านพูดถูก ผู้เฝ้าประตู"), ("If I am right, the gate opens.", "ถ้าข้าคิดถูก ประตูจะเปิด"), ("Was I right to trust you?", "ข้าไว้ใจเจ้าถูกแล้วหรือ"),
            })),

        new TargetFacts("Hindi", Iron: "लोहा", Silver: "चाँदी", WrongMetal: "सोना", Key: "चाबी", Sword: "तलवार",
            SilverKey: "चाँदी की चाबी", SilverKeyOrder: new[] { "चाँदी", "चाबी" }, IronSword: "लोहे की तलवार", IronSwordOrder: new[] { "लोह", "तलवार" },
            Lamp: ("लालटेन", "लैंप", new[]
            {
                ("Light the lantern.", "लालटेन जलाओ।"), ("The lantern is empty.", "लालटेन का तेल खत्म हो गया।"), ("Refill the lantern with oil.", "लालटेन में तेल भरो।"),
                ("The old lantern is broken.", "पुराना लैंप टूट गया है।"), ("Take the lantern with you.", "लैंप साथ ले जाओ।"), ("Where is the lantern?", "लैंप कहाँ है?"),
            }),
            Right: ("दाएँ", "सही", new[]
            {
                ("Turn right at the gate.", "फाटक पर दाएँ मुड़ो।"), ("The cellar is on the right.", "तहखाना दाएँ हाथ पर है।"), ("Take the right path.", "दाएँ वाला रास्ता लो।"),
                ("You are right, keeper.", "तुम सही हो, द्वारपाल।"), ("If I am right, the gate opens.", "अगर मैं सही हूँ, तो फाटक खुल जाएगा।"), ("Was I right to trust you?", "क्या तुम पर भरोसा करना सही था?"),
            })),

        // an Arabic item name makes the material an adjective: the pieces are found by their stems
        new TargetFacts("Arabic", Iron: "حديد", Silver: "فضة", WrongMetal: "ذهب", Key: "مفتاح", Sword: "سيف",
            SilverKey: "مفتاح فضي", SilverKeyOrder: new[] { "مفتاح", "فض" }, IronSword: "سيف حديدي", IronSwordOrder: new[] { "سيف", "حديد" },
            Lamp: ("فانوس", "مصباح", new[]
            {
                ("Light the lantern.", "أشعل الفانوس."), ("The lantern is empty.", "الفانوس فارغ."), ("Refill the lantern with oil.", "املأ الفانوس بالزيت."),
                ("The old lantern is broken.", "المصباح القديم مكسور."), ("Take the lantern with you.", "خذ المصباح معك."), ("Where is the lantern?", "أين المصباح؟"),
            }),
            Right: ("يمين", "محق", new[]
            {
                ("Turn right at the gate.", "انعطف يمينًا عند البوابة."), ("The cellar is on the right.", "القبو على اليمين."), ("Take the right path.", "اسلك الطريق الأيمن."),
                ("You are right, keeper.", "أنت محق أيها الحارس."), ("If I am right, the gate opens.", "إن كنت محقًا فستُفتح البوابة."), ("Was I right to trust you?", "هل كنت محقًا في الوثوق بك؟"),
            })),

        // Hebrew lines that tell the player what to do are impersonal (« יש ל… »): an imperative would pick a gender for the player
        new TargetFacts("Hebrew", Iron: "ברזל", Silver: "כסף", WrongMetal: "זהב", Key: "מפתח", Sword: "חרב",
            SilverKey: "מפתח כסף", SilverKeyOrder: new[] { "מפתח", "כסף" }, IronSword: "חרב ברזל", IronSwordOrder: new[] { "חרב", "ברזל" },
            Lamp: ("פנס", "מנורה", new[]
            {
                ("Light the lantern.", "יש להדליק את הפנס."), ("The lantern is empty.", "הפנס ריק."), ("Refill the lantern with oil.", "יש למלא את הפנס בשמן."),
                ("The old lantern is broken.", "המנורה הישנה שבורה."), ("Take the lantern with you.", "יש לקחת את המנורה."), ("Where is the lantern?", "איפה המנורה?"),
            }),
            Right: ("ימין", "צודק", new[]
            {
                ("Turn right at the gate.", "יש לפנות ימינה בשער."), ("The cellar is on the right.", "המרתף מימין."), ("Take the right path.", "יש ללכת בשביל הימני."),
                ("You are right, keeper.", "אתה צודק, שומר."), ("If I am right, the gate opens.", "אם אני צודק, השער ייפתח."), ("Was I right to trust you?", "צדקתי כשבטחתי בך?"),
            })),
    };

    /// <summary>The source of a game in <paramref name="language"/> (catalogue name or code), or null when no phrasebook is written for it.</summary>
    public static SourcePhrases? SourceOf(string language) =>
        Sources.FirstOrDefault(s => string.Equals(s.Language, language, StringComparison.OrdinalIgnoreCase) || string.Equals(s.Code, language, StringComparison.OrdinalIgnoreCase));

    /// <summary>The facts of <paramref name="language"/> as a target, or null when none are written for it: the cases that write in it are then not asked, and the screen says so.</summary>
    public static TargetFacts? TargetOf(string language) => Targets.FirstOrDefault(t => string.Equals(t.Language, language, StringComparison.OrdinalIgnoreCase));

    /// <summary>The other language of a place's traps: French, or English when the game is written in French.</summary>
    public static SourcePhrases OtherOf(SourcePhrases source) => SourceOf(source.Code == "fr" ? "en" : "fr")!;
}
