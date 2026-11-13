using System.Text;
using UnityGameTranslator.Manager.Core.GameFiles;

namespace UnityGameTranslator.Manager.Core.Checks;

/// <summary>
/// The class of a MonoBehaviour is found through its script reference — a file id and an object id —
/// into the MonoScripts of this file or of another one, named by the table of externals.
///
/// 🔴 Why: measured on six Mono games, a MonoBehaviour's script is in ANOTHER file all but a handful of
/// times, so a reader that resolves only the file's own scripts finds almost none, and says nothing. On
/// files built here, byte by byte: the three ways a script is reached, and the three ways it is not —
/// each of which must be named, never leave the object quietly without a class.
/// </summary>
internal static class MonoBehaviourScriptsChecks
{
    private static void Pad(BinaryWriter w) { while (w.BaseStream.Length % 4 != 0) w.Write((byte)0); }

    private static void Text(BinaryWriter w, string s)
    {
        var b = Encoding.UTF8.GetBytes(s);
        w.Write(b.Length);
        w.Write(b);
        Pad(w);
    }

    /// <summary>A MonoScript: m_Name, m_ExecutionOrder, m_PropertiesHash (16 bytes), m_ClassName, m_Namespace, m_AssemblyName.</summary>
    private static byte[] Script(string cls, string ns, string assembly)
    {
        var ms = new MemoryStream();
        var w = new BinaryWriter(ms);
        Text(w, cls);
        w.Write(0);
        w.Write(new byte[16]);
        Text(w, cls); Text(w, ns); Text(w, assembly);
        return ms.ToArray();
    }

    /// <summary>A MonoBehaviour's header: m_GameObject, m_Enabled, m_Script, m_Name — and one field after it, the game's own.</summary>
    private static byte[] Behaviour(int scriptFile, long scriptId, string name)
    {
        var ms = new MemoryStream();
        var w = new BinaryWriter(ms);
        w.Write(0); w.Write(0L);                  // m_GameObject
        w.Write((byte)1); Pad(w);                 // m_Enabled
        w.Write(scriptFile); w.Write(scriptId);   // m_Script
        Text(w, name);
        w.Write(12345);                           // a field the class declares: not the header's
        return ms.ToArray();
    }

    private static byte[] Put(string folder, string name, byte[] bytes)
    {
        var path = Path.Combine(folder, name);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllBytes(path, bytes);
        return bytes;
    }

    public static void TheClassOfAMonoBehaviour()
    {
        Program.Section("MonoBehaviours: the class of each, through its script reference");

        string folder = Path.Combine(Path.GetTempPath(), "ugt-check-scripts-" + Guid.NewGuid().ToString("N"));
        try
        {
            const int Mono = 114, MonoScript = 115;

            // The scripts live in globalgamemanagers.assets (path ids 10, 11), and in a bundle's entry CAB-77 (path id 5).
            Put(folder, "globalgamemanagers.assets", GameTextAssetsChecks.Serialized(new List<(long, byte[], int)>
            {
                (10, Script("Player", "Game.Core", "Assembly-CSharp"), MonoScript),
                (11, Script("Menu", "", "Assembly-CSharp"), MonoScript),
            }, "2021.3.27f1", -1, null));

            var bundled = GameTextAssetsChecks.Serialized(new List<(long, byte[], int)> { (5, Script("Shop", "Game.Ui", "Assembly-CSharp-firstpass"), MonoScript) },
                "2021.3.27f1", -1, null);
            Put(folder, "scripts.bundle", GameTextAssetsChecks.Bundle(bundled, "CAB-77", 0));

            // A level: its own script (file 0), one in globalgamemanagers (file 1), one in the bundle (file 2),
            // and four it cannot place: an empty reference, a file id past its table, a file the game does not hold,
            // an object id the file does not know.
            Put(folder, "level0", GameTextAssetsChecks.Serialized(new List<(long, byte[], int)>
            {
                (1, Script("Local", "Game", "Assembly-CSharp"), MonoScript),
                (100, Behaviour(0, 1, "own"), Mono),
                (101, Behaviour(1, 10, "player"), Mono),
                (102, Behaviour(1, 11, "menu"), Mono),
                (103, Behaviour(2, 5, "shop"), Mono),
                (104, Behaviour(0, 0, "missing"), Mono),
                (105, Behaviour(9, 5, "toofar"), Mono),
                (106, Behaviour(3, 5, "builtin"), Mono),
                (107, Behaviour(1, 999, "unknown"), Mono),
            }, "2021.3.27f1", -1, new[] { "globalgamemanagers.assets", "archive:/CAB-77/CAB-77", "Library/unity default resources" }));

            var read = MonoBehaviourScripts.Read(folder, "2021.3.27f1");
            string Class(string name) => read.Objects.Single(o => o.Name == name).Script?.FullName ?? "(none)";
            string Why(string name) => read.Objects.Single(o => o.Name == name).Why ?? "";

            Program.Check(read.Objects.Count == 8, "every MonoBehaviour is listed, placed or not", $"{read.Objects.Count} of 8");
            Program.Check(Class("own") == "Game.Local", "a script in the file itself", Class("own"));
            Program.Check(Class("player") == "Game.Core.Player" && Class("menu") == "Menu",
                "a script in another file of the folder, by the table of externals; no namespace gives the class alone", Class("player") + " / " + Class("menu"));
            Program.Check(Class("shop") == "Game.Ui.Shop" && read.Objects.Single(o => o.Name == "shop").Script!.Assembly == "Assembly-CSharp-firstpass",
                "a script in a bundle's entry, named archive:/CAB-…/CAB-…", Class("shop"));
            Program.Check(Class("missing") == "(none)" && Why("missing").Contains("missing script"),
                "an empty reference is said to be a missing script", Why("missing"));
            Program.Check(Class("toofar") == "(none)" && Why("toofar").Contains("points into 3"),
                "a file id past the table is named with how many files it points into", Why("toofar"));
            Program.Check(Class("builtin") == "(none)" && Why("builtin").Contains("unity default resources"),
                "a script in a built-in resource says so", Why("builtin"));
            Program.Check(Class("unknown") == "(none)" && Why("unknown").Contains("999"),
                "an object id the file does not know is named", Why("unknown"));
            Program.Check(read.Verdict == ReadVerdict.ReadInPart && read.Unplaced.Count() == 4, "some placed, some named: read in part", $"{read.Unplaced.Count()} unplaced");
        }
        finally { Directory.Delete(folder, true); }
    }
}
