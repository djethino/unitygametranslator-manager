using System.Xml;
using System.Xml.Linq;

namespace UnityGameTranslator.Manager.Core.Detection;

/// <summary>
/// The shape of a macOS application bundle, as a Unity game ships it:
///
/// <code>
/// &lt;folder&gt;/Game.app/Contents/Info.plist
///                       /MacOS/&lt;CFBundleExecutable&gt;      the binary
///                       /Resources/Data/                 what &lt;Game&gt;_Data is elsewhere
///                       /Frameworks/UnityPlayer.dylib, GameAssembly.dylib (IL2CPP)
/// </code>
///
/// 🔴 **The binary is named by Info.plist, not by the bundle.** Measured 2026-10-26: TapNinja.app
/// runs "Tap Ninja". The process the system lists, and the file a loader must start, carry that name.
///
/// ⚠ The game's folder — where the loaders go, beside the bundle — is the folder holding the .app,
/// not the .app itself: both BepInEx's and MelonLoader's macOS builds lay out that way.
/// </summary>
public static class MacBundle
{
    public const string Extension = ".app";

    public static bool IsBundleName(string name) =>
        name.EndsWith(Extension, StringComparison.OrdinalIgnoreCase);

    /// <summary>The bundles directly inside a folder.</summary>
    public static IEnumerable<string> BundlesIn(string folder)
    {
        try
        {
            return Directory.EnumerateDirectories(folder, "*" + Extension).ToList();
        }
        catch (Exception ex) when (Reading.Failed(ex))
        {
            Journal.Note("MacBundle.BundlesIn", $"{Sanitize.Path(folder)}: not readable ({ex.GetType().Name})");
            return [];
        }
    }

    public static string DataDirectoryOf(string bundle) => Path.Combine(bundle, "Contents", "Resources", "Data");

    public static string FrameworksOf(string bundle) => Path.Combine(bundle, "Contents", "Frameworks");

    /// <summary>
    /// The bundle a binary runs from — <c>X.app</c> for <c>X.app/Contents/MacOS/bin</c> — or null.
    /// Pure, so the checks can hold it.
    /// </summary>
    public static string? BundleOfBinary(string binary)
    {
        var macOs = Path.GetDirectoryName(binary);
        var contents = macOs is null ? null : Path.GetDirectoryName(macOs);
        var bundle = contents is null ? null : Path.GetDirectoryName(contents);

        return bundle is not null
               && Path.GetFileName(macOs) == "MacOS"
               && Path.GetFileName(contents) == "Contents"
               && IsBundleName(bundle)
            ? bundle
            : null;
    }

    /// <summary>
    /// Whether macOS runs this bundle from a temporary read-only copy: an application opened where it
    /// was downloaded, not yet moved (App Translocation). Nothing written there lasts.
    /// </summary>
    public static bool IsTranslocated(string bundle) =>
        bundle.Contains("/AppTranslocation/", StringComparison.Ordinal);

    /// <summary>The bundle a data folder belongs to, or null when it is not one of a bundle.</summary>
    public static string? BundleOfDataDirectory(string dataDirectory)
    {
        var resources = Path.GetDirectoryName(Path.TrimEndingDirectorySeparator(dataDirectory));
        var contents = resources is null ? null : Path.GetDirectoryName(resources);
        var bundle = contents is null ? null : Path.GetDirectoryName(contents);

        return bundle is not null
               && Path.GetFileName(Path.TrimEndingDirectorySeparator(dataDirectory)) == "Data"
               && Path.GetFileName(resources) == "Resources"
               && Path.GetFileName(contents) == "Contents"
               && IsBundleName(bundle)
            ? bundle
            : null;
    }

    /// <summary>
    /// The binary's file name: CFBundleExecutable, or the only file in Contents/MacOS when the
    /// property list cannot be read (a binary one, say). Null when neither answers.
    /// </summary>
    public static string? ExecutableName(string bundle)
    {
        var plist = Path.Combine(bundle, "Contents", "Info.plist");
        try
        {
            if (File.Exists(plist) && PlistString(File.ReadAllText(plist), "CFBundleExecutable") is { Length: > 0 } named)
                return named;
        }
        catch (Exception ex) when (Reading.Failed(ex))
        {
            Faults.Say("MacBundle.ExecutableName", ex, Sanitize.Path(plist));
        }

        var macOs = Path.Combine(bundle, "Contents", "MacOS");
        try
        {
            if (!Directory.Exists(macOs)) return null;
            var files = Directory.GetFiles(macOs);
            return files.Length == 1 ? Path.GetFileName(files[0]) : null;
        }
        catch (Exception ex) when (Reading.Failed(ex))
        {
            Faults.Say("MacBundle.ExecutableName", ex, Sanitize.Path(macOs));
            return null;
        }
    }

    /// <summary>Full path of the binary inside the bundle, or null.</summary>
    public static string? ExecutablePath(string bundle) =>
        ExecutableName(bundle) is { } name ? Path.Combine(bundle, "Contents", "MacOS", name) : null;

    /// <summary>
    /// A string value of the top-level dictionary of an XML property list, or null — for a binary
    /// list too ("bplist00…"), which is not XML. Pure, so the checks can hold it.
    ///
    /// ⚠ DTD ignored, not prohibited: every Info.plist names Apple's DTD, and .NET's default refuses
    /// any document that does.
    /// </summary>
    public static string? PlistString(string text, string key)
    {
        if (!text.TrimStart().StartsWith('<')) return null;

        try
        {
            var settings = new XmlReaderSettings { DtdProcessing = DtdProcessing.Ignore, XmlResolver = null };
            using var reader = XmlReader.Create(new StringReader(text), settings);
            var dict = XDocument.Load(reader).Root?.Element("dict");
            if (dict is null) return null;

            var children = dict.Elements().ToList();
            for (var i = 0; i + 1 < children.Count; i++)
            {
                if (children[i].Name == "key" && children[i].Value == key)
                    return children[i + 1].Name == "string" ? children[i + 1].Value.Trim() : null;
            }
            return null;
        }
        catch (XmlException ex)
        {
            // Not a property list we can read: the caller falls back on the bundle's only binary.
            Journal.Note("MacBundle.PlistString", $"not readable XML ({ex.Message})");
            return null;
        }
    }
}
