using System.Diagnostics;
using UnityGameTranslator.Manager.Core.Model;

namespace UnityGameTranslator.Manager.Core.Detection;

/// <summary>How a game is started, and why that route rather than the executable.</summary>
/// <param name="Target">A protocol address or an executable path.</param>
/// <param name="ThroughStore">True when a store is being asked to launch it.</param>
/// <param name="Why">One line for the tooltip, so the choice is never mute.</param>
public sealed record LaunchRoute(string Target, bool ThroughStore, string Why);

/// <summary>
/// Starting a game the tool has found.
///
/// ⚠ **The store's own route wins wherever there is one, and that is a correctness rule rather
/// than a courtesy.** Running the executable directly bypasses everything the store wraps around
/// it — and for this tool, one of those things is load-bearing: the Proton instructions it prints
/// tell people to put `WINEDLLOVERRIDES="winhttp=n,b" %command%` in Steam's LAUNCH OPTIONS. Those
/// options exist only when Steam starts the game. Launch the binary and the loader is never
/// injected, so the mod does nothing and the tool that told them to set it up looks broken.
///
/// On Windows the same route also avoids the other half: many Steam games initialise steam_api at
/// startup and simply exit, or pop "Steam must be running", when started from outside it.
///
/// Everything else runs from its executable, which is the honest general case: a DRM-free GOG
/// title, a game installed by hand, a folder somebody added themselves. There is nothing special
/// to write for any of them — the tool already found the binary and already writes mod files next
/// to it, so starting it is the smaller act of the two.
/// </summary>
public static class GameLaunch
{
    /// <summary>
    /// How this game would be started, or null when we have nothing to start it with.
    ///
    /// Null is a real answer: a folder we identified as a Unity game without pinning down its
    /// executable can be scanned, reported and even modded — the plugin goes beside the data
    /// folder — while still leaving nothing to press Play on.
    /// </summary>
    public static LaunchRoute? RouteFor(GameInstall game)
    {
        // ⚠ Steam first, and by id. steam://rungameid is the only route that applies the launch
        // options — which is where the Proton override lives, and without which the mod never
        // loads. It also works from Linux, where the executable is a Windows binary the desktop
        // has no idea what to do with.
        //
        // ⚠⚠ But ONLY for a game Steam itself told us about. An app id alone is not enough and
        // using it would launch the wrong game: SteamAppId falls back to reading steam_appid.txt
        // out of the folder, and that file travels with any copy of the game — a title moved out
        // of the library, a repack, a folder somebody added by hand. Handing its id to Steam
        // starts whatever Steam has under that id, which is a different copy, or nothing at all
        // with "you do not own this game". The folder in front of us is the one being managed and
        // modded; it is the one that has to start.
        if (game.Store == GameStore.Steam && game.SteamAppId is { Length: > 0 } appId)
        {
            return new LaunchRoute($"steam://rungameid/{appId}", true,
                "Started through Steam, so the game's launch options apply. Under Proton, UGT Mod "
                + "only loads with them.");
        }

        // Epic keeps its own id in the record we already read. Same reasoning as Steam: the
        // launcher signs the session in, and some titles refuse to start without it.
        if (game.Store == GameStore.Epic && game.StoreAppId is { Length: > 0 } epicId)
        {
            return new LaunchRoute(
                $"com.epicgames.launcher://apps/{Uri.EscapeDataString(epicId)}?action=launch&silent=true", true,
                "Started through the Epic launcher, which some titles require.");
        }

        // Off Windows, a Windows build outside Steam belongs to the launcher that holds its Wine
        // prefix (Heroic, Lutris, Bottles): started from here it would run without that prefix and
        // without the DLL override set there — or not at all. Nothing to press Play on.
        if (!OperatingSystem.IsWindows() && game.IsWindowsBuild) return null;

        // A macOS bundle is a folder: opened by the system (LaunchServices), like a double-click.
        if (game.ExecutablePath is { Length: > 0 } exe
            && (File.Exists(exe) || (MacBundle.IsBundleName(exe) && Directory.Exists(exe))))
        {
            return new LaunchRoute(exe, false,
                "Started directly: this game needs no launcher.");
        }

        return null;
    }

    /// <summary>
    /// Where the Wine DLL override goes for this game, and what to write there — one sentence and
    /// one line, for the install report and the game's card alike.
    ///
    /// 🔴 Not only Steam's (2026-09-28): a Windows build from Heroic, Lutris or Bottles runs through
    /// Wine too, and its override is an environment variable in that launcher's settings. Told
    /// "Steam launch options" for such a game, somebody had nowhere to put it.
    /// </summary>
    public static (string Where, string Setting) DllOverrideAdvice(GameInstall game, string dll) =>
        game.RunsUnderProton
            ? ("Set this as the game's Steam launch options:",
               $"WINEDLLOVERRIDES=\"{dll}=n,b\" %command%")
            : ($"Add this environment variable in the game's settings in its launcher ({WineLaunchers}):",
               $"WINEDLLOVERRIDES={dll}=n,b");

    /// <summary>The launchers that give a Windows game its Wine on this system, named for the advice above.</summary>
    private static string WineLaunchers => OperatingSystem.IsMacOS() ? "CrossOver, Whisky, Heroic" : "Heroic, Lutris, Bottles";

    /// <summary>
    /// How this game runs on this computer — native, Proton or Wine — or null on Windows, where
    /// every game is native and saying so would be noise.
    ///
    /// ⚠ One answer for the game's card and the command line alike (user, 2026-09-28: which of the
    /// three it is decides what setting up the mod asks of the person).
    /// </summary>
    public static string? RunsWith(GameInstall game)
    {
        if (OperatingSystem.IsWindows()) return null;
        if (game.RunsUnderProton) return "Proton";
        if (game.IsWindowsBuild) return "Wine";
        return OperatingSystem.IsMacOS() ? "macOS (native)" : "Linux (native)";
    }

    /// <summary>
    /// Starts it, and says what went wrong rather than throwing into an interface.
    ///
    /// ⚠ UseShellExecute for both cases, which is what makes one call serve a protocol address and
    /// an executable alike — and on Linux hands a steam:// address to the desktop rather than
    /// trying to run it. The working directory is set for the executable case: a Unity game
    /// started from elsewhere can fail to find its own data folder.
    /// </summary>
    /// <returns>Null when it started, or a sentence fit to show when it did not.</returns>
    /// <param name="started">
    /// The process started, for a direct launch — whose end, before the game is seen, is what gives
    /// the hand back at once (<see cref="LaunchWatch"/>). Null through a store: the process there is
    /// the store's, and its end says nothing about the game.
    /// </param>
    public static string? Start(LaunchRoute route, out Process? started)
    {
        started = null;
        try
        {
            var info = new ProcessStartInfo
            {
                FileName = route.Target,
                UseShellExecute = true,
            };

            if (!route.ThroughStore)
                info.WorkingDirectory = Path.GetDirectoryName(route.Target) ?? "";

            var process = Process.Start(info);

            // A bundle is handed to `open`, which returns at once: its end says nothing about the
            // game, exactly like a store's process.
            if (route.ThroughStore || MacBundle.IsBundleName(route.Target)) process?.Dispose();
            else started = process;
            return null;
        }
        catch (Exception ex)
        {
            // The common one is a store that is not installed, which the message should say
            // plainly rather than reporting a Win32 error nobody can act on.
            return route.ThroughStore
                ? $"The store app could not start the game ({ex.Message}). Check that it is installed."
                : $"The game could not be started ({ex.Message}).";
        }
    }
}
