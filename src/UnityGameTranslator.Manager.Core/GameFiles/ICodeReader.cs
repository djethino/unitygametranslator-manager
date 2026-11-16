namespace UnityGameTranslator.Manager.Core.GameFiles;

/// <summary>
/// WHAT READS A GAME'S CODE, whatever it was built with: the literals the code holds and who consumes each (what a text is FOR), and how a name the game shows is MADE (<see cref="Extraction.CodeFacts"/>).
/// Everything that uses them — the inventory, the tokens, the recipes — asks this and never knows which reader answered; the tables are the same. A Mono game's code is read as IL
/// (<see cref="MonoCodeReader"/>). The code of an IL2CPP game is native: its reader is another class behind this same interface (<see cref="Il2CppCodeReader"/>, with LibCpp2IL and Iced; audit:
/// <c>analyse/audit-dependances-il2cpp-2026-11-15.md</c>).
/// </summary>
public interface ICodeReader
{
    /// <summary>Every literal of the code with the method that consumes it (`code:Dll|consumer`), in reading order, with what could not be read.</summary>
    CodeLiteralsReading Literals();

    /// <summary>How the game's code makes the names it shows: the call tables, the fields written, the arrays filled.</summary>
    CodeFactsReading Facts();
}

/// <summary>A Mono game's code, read from its `Managed` folder as IL (metadata only: nothing is loaded or run).</summary>
public sealed class MonoCodeReader : ICodeReader
{
    private readonly string _managedFolder;

    public MonoCodeReader(string managedFolder) { _managedFolder = managedFolder; }

    public CodeLiteralsReading Literals() => MonoCodeLiterals.Read(_managedFolder);

    public CodeFactsReading Facts() => MonoCodeFacts.Read(_managedFolder);
}

/// <summary>The reader of a game's code, chosen by how the game was built.</summary>
public static class CodeReaders
{
    /// <summary>
    /// The reader of this game's code, or null when none is written for the way it was built: said by the caller, never read in part. An IL2CPP game (a `GameAssembly` beside it) is read from its native code
    /// (<see cref="Il2CppCodeReader"/>); a game with neither a `Managed` folder nor IL2CPP metadata has none.
    /// </summary>
    public static ICodeReader? For(string game, string dataFolder)
    {
        if (File.Exists(Path.Combine(game, "GameAssembly.dll"))) return Il2CppMetadata.PathIn(dataFolder) is null ? null : new Il2CppCodeReader(game, dataFolder);
        string managed = Path.Combine(dataFolder, "Managed");
        return Directory.Exists(managed) ? new MonoCodeReader(managed) : null;
    }
}
