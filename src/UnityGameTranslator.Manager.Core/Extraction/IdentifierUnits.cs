using UnityGameTranslator.Manager.Core.Extraction.Questions;
using UnityGameTranslator.Manager.Core.GameFiles;

namespace UnityGameTranslator.Manager.Core.Extraction;

/// <summary>
/// A unit whose every text is an IDENTIFIER — a key (<c>talk_0059544E27AAB44C</c>), a file name (<c>video_00000002.mp4</c>), a path
/// (<c>Prefabs/CameraEffect/Shaft_3</c>) — is set aside before the routing, with no question asked: no player reads such a text, and
/// a sheet's key columns alone are hundreds of questions (2026-11-22, asked by the user: « une passe préliminaire […] sans perdre de
/// textes »). Prudent by construction, so that no text a player reads is lost:
/// · the unit holds more texts than one question shows of it (<see cref="RoutingQuestion.Shown"/>): a handful proves nothing;
/// · EVERY text, not most: one text with a space, or any other character, and the unit is asked as before;
/// · a text is an identifier only when it is made of letters, digits and <c>_ . / \ - :</c> alone AND holds an underscore, a slash,
/// or a dot between two letters or digits — so a plain word (« Start », « OK », « Stage1 ») is never one.
/// What is set aside is counted in the pass's summary.
/// </summary>
public static class IdentifierUnits
{
    public static bool IdentifiersOnly(GameUnit unit) =>
        unit.Texts.Count > RoutingQuestion.Shown && unit.Texts.All(IsIdentifier);

    public static bool IsIdentifier(string text)
    {
        if (text.Length == 0) return false;
        bool marked = false;
        for (int i = 0; i < text.Length; i++)
        {
            char c = text[i];
            if (Word(c)) continue;
            if (c is '_' or '/' or '\\') { marked = true; continue; }
            if (c is '.' && i > 0 && i + 1 < text.Length && Word(text[i - 1]) && Word(text[i + 1])) { marked = true; continue; }
            if (c is '-' or ':' or '.') continue;
            return false;
        }
        return marked;
    }

    /// <summary>A letter of a real script (the socle's Unicode data, never the runtime's) or an ASCII digit — what an identifier is made of.</summary>
    private static bool Word(char c) => c is >= '0' and <= '9' || !char.IsSurrogate(c) && UnityGameTranslator.Common.Writing.ScriptOfLetter(c) is not null;
}
