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
/// <param name="Lamp">Two words that name one lantern of the game (lantern, lamp), and six English lines with their translation, three with each word.</param>
/// <param name="Right">Two words for the two senses of « right » (the side, being correct), and six English lines with their translation, three with each sense.</param>
public sealed record TargetFacts(string Language, string Iron, string Silver, string WrongMetal, string Key, string Sword,
                                 string SilverKey, string[] SilverKeyOrder, string IronSword, string[] IronSwordOrder,
                                 (string One, string Other, (string English, string Line)[] Lines) Lamp,
                                 (string Side, string Correct, (string English, string Line)[] Lines) Right);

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
    };

    /// <summary>The source of a game in <paramref name="language"/> (catalogue name or code), or null when no phrasebook is written for it.</summary>
    public static SourcePhrases? SourceOf(string language) =>
        Sources.FirstOrDefault(s => string.Equals(s.Language, language, StringComparison.OrdinalIgnoreCase) || string.Equals(s.Code, language, StringComparison.OrdinalIgnoreCase));

    /// <summary>The facts of <paramref name="language"/> as a target, or null when none are written for it: the cases that write in it are then not asked, and the screen says so.</summary>
    public static TargetFacts? TargetOf(string language) => Targets.FirstOrDefault(t => string.Equals(t.Language, language, StringComparison.OrdinalIgnoreCase));

    /// <summary>The other language of a place's traps: French, or English when the game is written in French.</summary>
    public static SourcePhrases OtherOf(SourcePhrases source) => SourceOf(source.Code == "fr" ? "en" : "fr")!;
}
