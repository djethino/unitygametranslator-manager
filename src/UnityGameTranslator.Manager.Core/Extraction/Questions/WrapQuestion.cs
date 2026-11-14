namespace UnityGameTranslator.Manager.Core.Extraction.Questions;

/// <summary>
/// THE QUESTION OF A TEXT IN A COLUMN (a letter, an article, a plaque, a sentence cut over two lines in any script): the model breaks its translation where its own words run out of room, and the
/// socle refuses it for a count of line breaks. No rule tells a column's break from a line meant on its own (a menu, a form, credits, a poem: the same shape; a width in characters means nothing
/// from one script to another), so the model is asked, once per text: does a sentence go on from one line to the next? Yes/no (<see cref="ShapingQuestion.YesNoSchema"/>), no reasoning. The form
/// measured on 114 labelled texts of six games gave 111, the same three times in a row, no list, menu or form said yes.
/// </summary>
public static class WrapQuestion
{
    /// <summary>What the model is told before the question.</summary>
    public const string Instruction = "You look at texts a video game shows. Answer only with what is asked.";

    /// <summary>The text as the question shows it: each line break marked, then kept.</summary>
    public static string Shown(string text) => text.Replace("\r", "").Replace("\n", "⏎\n");

    public static string Of(string text) =>
        $"Text:\n{Shown(text)}\n\n(⏎ is a line break.) Does a sentence of this text go on from one line to the next, a line ending in the middle of it?";
}
