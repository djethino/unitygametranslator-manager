using UnityGameTranslator.Manager.Core.GameFiles;

namespace UnityGameTranslator.Manager.Core.Checks;

/// <summary>
/// The tree of a game's scenes: each Transform names its GameObject and its parent Transform, and the
/// answer is "this GameObject sits under that one".
///
/// 🔴 Why: the parent is named by the PARENT TRANSFORM, not by its object, so an answer read straight off
/// the father's id is a wrong object. And a parent that is not in the same file must be said, never
/// followed to a guess. On files built here, byte by byte.
/// </summary>
internal static class SceneTreeChecks
{
    private const int Transform = 4, RectTransform = 224;

    /// <summary>A Transform (2017.1 to 2021.1): m_GameObject, rotation, position, scale, m_Children, m_Father.</summary>
    private static byte[] Node(int objectFile, long gameObject, int fatherFile, long father, bool rect = false, int extraBytes = 0)
    {
        var ms = new MemoryStream();
        var w = new BinaryWriter(ms);
        w.Write(objectFile); w.Write(gameObject);
        for (int i = 0; i < 4 + 3 + 3; i++) w.Write(1f);   // rotation, position, scale
        w.Write(0);                                         // no children listed: not what is asked
        w.Write(fatherFile); w.Write(father);
        if (rect) for (int i = 0; i < 10; i++) w.Write(0f); // anchors, position, size, pivot
        w.Write(new byte[extraBytes]);
        return ms.ToArray();
    }

    public static void TheParentOfAnObject()
    {
        Program.Section("Scene tree: the parent of each GameObject, through the parent Transform");

        string folder = Path.Combine(Path.GetTempPath(), "ugt-check-tree-" + Guid.NewGuid().ToString("N"));
        try
        {
            Directory.CreateDirectory(folder);
            // Transforms 10, 11, 12 under GameObjects 100, 101, 102: 11 is under 10, 12 under 11, 10 is a root.
            // A RectTransform 13 (GameObject 103) is under 12. Transform 14 (GameObject 104) names a parent in file 1.
            // Transform 15 (GameObject 105) names a parent Transform (99) this file does not hold.
            File.WriteAllBytes(Path.Combine(folder, "level0"), GameTextAssetsChecks.Serialized(new List<(long, byte[], int)>
            {
                (10, Node(0, 100, 0, 0), Transform),
                (11, Node(0, 101, 0, 10), Transform),
                (12, Node(0, 102, 0, 11), Transform),
                (13, Node(0, 103, 0, 12, rect: true), RectTransform),
                (14, Node(0, 104, 1, 10), Transform),
                (15, Node(0, 105, 0, 99), Transform),
            }, "2018.4.0f1", -1, new[] { "globalgamemanagers.assets" }));

            var read = SceneTree.Read(folder, "2018.4.0f1");
            var file = read.Files.SingleOrDefault();
            long Parent(long o) => file is not null && file.Parents.TryGetValue(o, out var p) ? p : -1;

            Program.Check(read.Transforms == 6, "every Transform and RectTransform is read", $"{read.Transforms} of 6");
            Program.Check(Parent(101) == 100 && Parent(102) == 101, "a Transform's object sits under the OBJECT of its parent Transform (not the parent's id)", $"{Parent(101)} / {Parent(102)}");
            Program.Check(Parent(103) == 102, "a RectTransform is read the same way", Parent(103).ToString());
            Program.Check(Parent(100) == -1, "a root has no parent", Parent(100).ToString());
            Program.Check(read.FathersElsewhere == 1 && Parent(104) == -1, "a parent in another file is counted and not followed", $"{read.FathersElsewhere} / {Parent(104)}");
            Program.Check(read.FathersMissing == 1 && Parent(105) == -1, "a parent the file does not hold is counted and not followed", $"{read.FathersMissing} / {Parent(105)}");
            Program.Check(read.Verdict == ReadVerdict.Read && file!.Parents.Count == 3, "read, with only the real links", $"{read.Verdict}, {file.Parents.Count} links");

            // An object whose bytes do not fit its layout is refused and named; the others are still read.
            File.WriteAllBytes(Path.Combine(folder, "level1"), GameTextAssetsChecks.Serialized(new List<(long, byte[], int)>
            {
                (1, Node(0, 200, 0, 0), Transform),
                (2, Node(0, 201, 0, 1), Transform),
                (3, Node(0, 202, 0, 1, extraBytes: 4), Transform),
            }, "2018.4.0f1", -1, new[] { "globalgamemanagers.assets" }));
            var part = SceneTree.Read(folder, "2018.4.0f1");
            Program.Check(part.Verdict == ReadVerdict.ReadInPart && part.NotRead.Count == 1 && part.NotRead[0].PathId == 3,
                "a Transform that does not fit its layout is refused by name; the others are read", $"{part.Verdict}, {part.NotRead.Count} refused");
            Program.Check(part.Files.Any(f => f.File == "level1" && f.Parents.TryGetValue(201, out var p) && p == 200),
                "the others of its file are still linked", string.Join(",", part.Files.Select(f => f.File)));
        }
        finally { Directory.Delete(folder, true); }
    }
}
