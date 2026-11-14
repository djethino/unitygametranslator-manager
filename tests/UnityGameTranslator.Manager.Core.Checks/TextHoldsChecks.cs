using UnityGameTranslator.Manager.Core.Extraction;

namespace UnityGameTranslator.Manager.Core.Checks;

/// <summary>Whether a translation holds a word: its edges are the socle's (WordGlue), its case the socle's (Names). Every text here is invented.</summary>
internal static class TextHoldsChecks
{
    public static void Edges()
    {
        Program.Section("Holding a word: edges and case as the socle reads them");

        Program.Check(TextHolds.Holds("Les impasses sont rares", "Impasse") && TextHolds.Holds("Les IMPASSES sont rares", "impasse") && TextHolds.Holds("Éléments", "éLÉMENT"),
            "a word is held in any case and in an inflected form (the ending the file does not record: two letters of a word of six or more)", "");
        Program.Check(!TextHolds.Holds("Les ximpasses sont rares", "Impasse") && !TextHolds.Holds("Bleu", "Blanc"), "never inside a longer word, and a short word stays whole", "");
        Program.Check(TextHolds.Holds("<color=#6A6E7B>Impasse,</color> Pièce", "Impasse") && TextHolds.Holds("Allez à [!v*0]Impasse", "Impasse"),
            "a tag or a slot beside the word is an edge: the text is read as the player sees it", "");
        Program.Check(TextHolds.Holds("使用炎魔之力", "炎魔") && TextHolds.Holds("炎魔", "炎魔") && !TextHolds.Holds("使用火焰之力", "炎魔"),
            "in a script written without spaces a word glued into a sentence is found: between two ideographs there is an edge", "");
        Program.Check(GameTokens.StandsInSentence("Hello #Name# and welcome", "#Name#") && GameTokens.StandsInSentence("你好#Name#欢迎", "#Name#") && GameTokens.StandsInSentence("こんにちは#Name#さん", "#Name#")
                      && !GameTokens.StandsInSentence("#Name#", "#Name#") && !GameTokens.StandsInSentence("Assets/#Name#_icon", "#Name#"),
            "a token stands in a sentence when the text around it holds a space, or a letter of a script that writes none; an identifier holds neither", "");
        Program.Check(TextChars.HasLetter("42 %") == false && TextChars.HasLetter("42 é") && TextChars.HasLetter("𠀀") && TextChars.HasLetter("😀") == false && TextChars.IsLayout(" \t\n") && !TextChars.IsLayout(" a "),
            "a letter is the socle's, a letter outside the first plane too, and a layout is nothing but spaces and controls", "");
        Program.Check(!TextHolds.Holds("<color=Impasse>Rien</color>", "Impasse") && !TextHolds.Holds("Allez [!Impasse] vite", "Impasse"), "a word written inside a tag or a slot is not text", "the socle reads the tag edges; the letters of the markup itself are still not the game's words");
        Program.Check(TextHolds.Holds("Modules d’échange", "Module d'Échange"), "the typographic apostrophe is the same mark", "");
        // what it does not find, said: a prefix glued to an Arabic word, as the socle's own finding does not find it either
        Program.Check(!TextHolds.Holds("افتح بالمفتاح", "المفتاح"), "an Arabic word with its prefix glued (a preposition) is not found: the socle does not find it either, it asks the file's recorded forms", "");
    }
}
