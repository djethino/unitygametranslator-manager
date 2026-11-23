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
