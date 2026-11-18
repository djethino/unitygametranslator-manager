namespace UnityGameTranslator.Manager.Core.Extraction.Questions;

/// <summary>
/// THE LINE END OF A QUESTION'S LIST — the one the prototype's questions were written with, and every recorded answer measured with: CR LF between the lines it wrote one by one (the
/// place, the count, each text shown), a bare LF where its words held one. Written here as a constant, the same on every system.
///
/// 🔴 Not a matter of taste: the same routing question with LF alone is answered differently by the same model on the places a model hesitates over (a place of English error messages
/// answered « none » twice with LF, « all » twice as the prototype wrote it). What a model was measured on is what it is asked.
/// </summary>
public static class QuestionLines
{
    public const string End = "\r\n";
}
