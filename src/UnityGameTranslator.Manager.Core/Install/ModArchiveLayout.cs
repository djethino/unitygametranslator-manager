using UnityGameTranslator.Manager.Core.Model;

namespace UnityGameTranslator.Manager.Core.Install;

/// <summary>
/// Where each file of a UGT Mod archive goes in the game. All of it goes to the loader's plugin folder, except the
/// <c>patchers/</c> folder the BepInEx 6 IL2CPP archive carries: BepInEx loads those from <c>BepInEx/patchers</c> only,
/// before any plugin. In the plugin folder it is ignored, and the games it is for stop at start-up.
/// </summary>
public static class ModArchiveLayout
{
    public const string PatcherAssemblyName = "UnityGameTranslator.InteropPatcher.dll";

    private const string ArchiveFolder = "patchers/";
    private const string Plugins = "BepInEx/plugins/";

    /// <summary>The patcher folder matching a plugin folder, or null for a loader that has none. Pure.</summary>
    public static string? PatcherDirOf(LoaderDescriptor loader)
    {
        var dir = loader.PluginDir.Replace('\\', '/').Trim('/');
        return loader.Id.Equals("bepinex6-il2cpp", StringComparison.OrdinalIgnoreCase)
               && dir.StartsWith(Plugins, StringComparison.OrdinalIgnoreCase) && dir.Length > Plugins.Length
            ? "BepInEx/patchers/" + dir[Plugins.Length..]
            : null;
    }

    /// <summary>The place of an archive's file, relative to the game. Pure.</summary>
    public static string TargetOf(string relative, LoaderDescriptor loader) =>
        PatcherDirOf(loader) is { } patchers && relative.StartsWith(ArchiveFolder, StringComparison.OrdinalIgnoreCase)
            ? $"{patchers}/{relative[ArchiveFolder.Length..]}"
            : $"{loader.PluginDir}/{relative}";
}
