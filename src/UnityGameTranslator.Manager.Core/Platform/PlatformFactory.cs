using System.Runtime.InteropServices;

namespace UnityGameTranslator.Manager.Core.Platform;

public static class PlatformFactory
{
    /// <summary>
    /// Whether <see cref="Create"/> has an adapter for the running OS — asked before, rather than
    /// learned from its refusal, by the callers that have something else to do on such a system.
    /// </summary>
    public static bool IsSupported =>
        RuntimeInformation.IsOSPlatform(OSPlatform.Windows) || RuntimeInformation.IsOSPlatform(OSPlatform.Linux)
        || RuntimeInformation.IsOSPlatform(OSPlatform.OSX);

    /// <summary>
    /// Resolves the adapter for the running OS. ⚠ macOS has its own, never Linux's: its Steam paths,
    /// its .app bundles and its code-signing rules all differ (analyse/manager-macos.md).
    /// </summary>
    public static IPlatform Create()
    {
        if (RuntimeInformation.IsOSPlatform(OSPlatform.Windows))
            return new WindowsPlatform();

        if (RuntimeInformation.IsOSPlatform(OSPlatform.Linux))
            return new LinuxPlatform();

        if (RuntimeInformation.IsOSPlatform(OSPlatform.OSX))
            return new MacPlatform();

        throw new PlatformNotSupportedException(
            $"Unsupported operating system: {RuntimeInformation.OSDescription}");
    }
}
