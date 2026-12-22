# UnityGameTranslator Manager

Finds the Unity games on your machine, tells you what each one needs, and sets up
[UnityGameTranslator](https://github.com/djethino/unitygametranslator) on it — mod loader
included — without touching anything that was already there. It can also prepare a game's
translation before you play, from the game's own files ([Smart](#smart), in beta).

<p align="center">
  <img src="docs/screenshots/game-card.webp" alt="UGT Manager: the list of Unity games found, and one game's card with its translation and its setup" width="720">
</p>

> **Status: beta**, like the rest of the project. It finds games, installs and removes the mod
> and its loader, writes your settings into each game and fetches community translations — all of
> it against real games, not fixtures. The Windows build is not signed with a paid certificate.
> Smart and macOS are newer still: they are in the [beta version](#beta-version) only.

## Why

Installing the mod by hand means knowing whether your game is Mono or IL2CPP, picking the right
mod loader, choosing one of five builds, and extracting it into the right folder. That is a fair
amount to ask of someone who just wants to play in their own language.

This tool answers those questions for you, and it can also tell you something no other installer
can: **whether the community has already translated this game**.

## What it does

- Finds Unity games from Steam, Epic, GOG, and plain folders
- Identifies the scripting backend (Mono / IL2CPP), the Unity version and the architecture
- Detects a mod loader that is already installed — and never replaces it
- Warns you, and refuses, when a game ships an anti-cheat
- Shows the community translations available for that game, and installs the one you pick
- Says where you stand on a translation you took part in: the one you publish, or a branch of it
- Writes your settings into each game's own configuration, so the mod asks nothing on first run
- Installs the loader and the matching plugin build, keeping your settings and translations
- Uninstalls exactly what it installed, and nothing else
- Prepares a translation before you play, from the game's own files (Smart extraction), and
  improves a translation that already exists (Smart optimization) — in beta, see [Smart](#smart)
- Tests AI models for the mod and for Smart, each kind of question on its own
- Lists the fonts inside a game's own files and exports them to a folder you choose, to adapt one
  for your own use (game fonts have their own licences)
- Keeps a log of each launch in its data folder (`manager.log`, `manager-cli.log`), on your machine
  only

## Smart

> **Smart is in beta.** It comes with the beta versions of UGT Manager and UGT Mod, and it needs
> both: an older mod cannot read a translation made with Smart. See [Beta version](#beta-version).

The mod translates a game **while you play**: a text is translated when it first appears. Smart is
the other way, and it runs in UGT Manager **before you play**, with an AI model of your choice:

- **Smart extraction** reads the game's files and code, finds the texts a player reads, and
  prepares a whole translation: names first, so one thing has one word everywhere, then each text,
  then checks.
- **Smart optimization** starts from a translation that already exists, made while playing or
  shared by someone else. It finds the names and gives each one word, links the sentences to them,
  turns lines that differ only by a name into one line with a slot, and runs the same checks.

Both do what a person would do to translate a game, with algorithms, and ask the model only where
a judgement is needed. The result is applied to the game with **Apply**, after a backup.

Smart extraction never changes a line a person wrote or checked. Smart optimization takes those
lines as the reference: when they translate the same thing in two ways, the way most of them use is
kept and the others are changed to match. **Changes** lists every line before you apply, a person's
lines first.

Not read yet by Smart extraction: IL2CPP games made with Unity 6000.3 or later, and Linux or macOS
builds of IL2CPP games. UGT Manager says so before it starts. Smart optimization reads no game file,
so it works on every game.

A pass asks thousands of questions: with a local model it can take hours, and it uses the graphics
card and memory the whole time. The game must be closed. When you translate while playing, the
model shares the graphics card's memory with the game, so it has to stay small; during a pass the
model has the whole card, so a bigger one fits.

> **Online AI services cost money.** They bill every request, and a Smart pass sends a great many.
> The cost is yours: check your provider's prices and limits first. A model on your own computer
> is free.

## What it does not do

- Manage other people's mods — this is not a mod manager
- Host anything: every download comes from the official source, checksum verified
- Collect anything: no telemetry, no analytics. The one identifier that ever leaves is a random
  number drawn on first run, sent to our own site with your account so your games can be grouped
  by machine — never to anyone else, and never on an anonymous call. If something goes wrong,
  `diagnose` prints a report *you* choose to share
- Require an account: finding, downloading and installing translations is anonymous. Signing in
  exists, and is only ever needed to publish your own — the tool is complete without it

## Beta version

Smart and the macOS app are in the beta version for now. Two ways to get it:

- **You already have UGT Manager**: open **Settings**, set **Update channel** to **Beta (test
  releases)**, press **Apply**, then **Check now**.
- **You do not have it yet**: on the
  [releases page](https://github.com/djethino/unitygametranslator-manager/releases), take the
  newest release marked **Pre-release**.

Then do the same for the mod: in **Mod defaults**, set **Update channel** to **Beta (test
releases)** and press **Apply**. UGT Manager offers the beta of UGT Mod for your games.

To go back, set both channels to **Stable**: you get the next stable releases.

## Install

Download the file for your system from the
[releases page](https://github.com/djethino/unitygametranslator-manager/releases):

- **Windows**: the `.zip`. Unzip it anywhere and run `UnityGameTranslatorManager.exe`.
- **Linux, SteamOS, Bazzite**: the `.AppImage`. Allow it to run as a program (in Dolphin:
  Properties → Permissions → "Is executable"; or `chmod +x`), then open it. The `.tar.gz` holds
  the same program without the AppImage wrapper.
- **macOS** ([beta version](#beta-version) only for now): the `osx-arm64.tar.gz` for a Mac with Apple Silicon (M1 and later), the
  `osx-x64.tar.gz` for an Intel Mac. Double-click it to unpack, move **UGT Manager** to the
  Applications folder, then open it.

On Windows and Linux there is nothing to install: it is a single program, and it offers to install
itself properly if you want to keep it around — a menu entry, an uninstaller, and `.ugtpack` files
that open in it. On macOS the Applications folder is the installation, the Trash removes it, and
`.ugtpack` files open in it with nothing to set up.
See [Supported systems](#supported-systems).

> **Windows SmartScreen will warn you.** This build is not signed with a paid certificate, and an
> unknown executable with no reputation is exactly what SmartScreen exists to flag. Check the
> download against its published `.sha256` — every release carries one beside the archive — and
> the whole source is here.

> **macOS will not open it the first time.** The app is signed, but not notarized by Apple, which
> takes a paid Apple account. Open it once, then go to **System Settings → Privacy & Security**,
> click **Open Anyway** next to UGT Manager and enter your password. This is needed once: the
> updates UGT Manager downloads itself open without it.

The whole project is young — the mod and the site as much as this tool. Its normal releases reach
everyone; what still needs testers goes to the [beta version](#beta-version) first.

## Command line

The same engine, without the interface. Useful for support and for scripting.

It is the same program: given a command it answers on the console instead of opening the window.
There is nothing extra to download, and nothing to keep in step.

```
ugt-manager scan [--all]        List the Unity games found on this machine
                 [--texts]      ...with the kinds of text each game shows and contains
ugt-manager report <game>       Everything known about one game
ugt-manager catalog             Show the loader catalog and where it came from
ugt-manager diagnose            Printable report, safe to paste into an issue
ugt-manager self-update         Update this tool itself
```

On Windows `ugt-manager.cmd` sits beside the executable and is the way to run commands: the
executable is a window program, so that opening the tool never puts a console on your screen, and
going through the small batch file is what keeps `> log.txt` and exit codes working from a
PowerShell prompt. On Linux there is no such thing — run `unitygametranslator-manager` directly. On
macOS the program is inside the app:
`"/Applications/UGT Manager.app/Contents/MacOS/unitygametranslator-manager" scan`.

Add `--offline` to any command to skip every network call. Run it with no command, or drop a game
folder onto it, and you get the window.

## Supported systems

| System | Status |
|---|---|
| Windows | Supported |
| Linux / SteamOS | Supported — tested on Bazzite (KDE Plasma, Steam), the same desktop as SteamOS's Desktop Mode |
| macOS | Beta — tested in a macOS virtual machine (Intel), not yet on a real Mac. See below |

### Linux and SteamOS

Run UGT Manager in Desktop Mode. It finds your Steam libraries and handles both kinds of game you
meet there, with nothing to type into Steam:

- **Native Linux games**: UGT Manager starts the game through its mod loader from any launcher.
  If Steam updates the game (or "Verify integrity of game files" is used), the game starts without
  the mod again: the game's page says so, and **Update** sets it back up.
- **Windows games through Proton**: start the game once before installing, so that Steam creates
  its Proton folder. UGT Manager then writes the setting the mod loader needs there. If the game
  has never been started, UGT Manager shows the launch option to use instead.
- **Windows games through Heroic, Lutris or Bottles**: UGT Manager shows the setting to add in
  that launcher.

Not tested yet: a Steam Deck itself (as opposed to Bazzite), and MelonLoader in native Linux
games. In Game Mode there is no keyboard, so the key that opens UGT Mod in a game needs one —
[see the mod's README](https://github.com/djethino/UnityGameTranslator#linux-and-steamos).

### macOS

UGT Manager finds your Steam library and the games in it, with nothing to type into Steam:

- **Mac games (Mono)**: UGT Manager starts the game through its mod loader, from Steam, Finder or
  any launcher. If Steam updates the game, the game's page says so, and **Update** sets it back up.
  When a game was built without parts of .NET or Unity that the mod needs, UGT Manager adds them
  from Unity's own downloads (about 500 MB, once per Unity version).
- **Mac games (IL2CPP)**: UGT Manager installs BepInEx 6. MelonLoader 0.7.3 stops on macOS before
  loading any mod in these games (a MelonLoader issue).
- **Smart** reads Mac games built with Mono. Not tried on a real Mac yet.

What has been tested: Mono and IL2CPP Mac games from Steam, on an Intel Mac (a virtual machine),
up to UGT Mod running in the game. What has not, and where your feedback is welcome — it should
work, but nobody has confirmed it yet:

- **Apple Silicon Macs** (M1 and later). One known limit: MelonLoader only exists for Intel, so on
  Apple Silicon a game that runs natively gets BepInEx.
- **Windows games through CrossOver, Whisky or another Wine**: UGT Manager looks for them in your
  CrossOver and Whisky bottles, installs the Windows version of the mod loader, and writes the
  setting it needs into the bottle — for that game only, so the other games of the bottle are not
  touched. For a game it does not find, add its folder by hand.

If something does not work on your Mac, [open an issue](https://github.com/djethino/unitygametranslator-manager/issues)
with the output of `diagnose` (see [Command line](#command-line)).

## The loader catalog

Nothing about a mod loader's on-disk layout is hardcoded. It all lives in
[`loaders.json`](https://github.com/djethino/unitygametranslator-catalogs/blob/main/loaders.json),
a public data repository the tool fetches at runtime.

That is deliberate: BepInEx and MelonLoader have both changed their layout more than once, and a
tool that cannot update itself would break for everyone on the same day. This way, a layout
change is fixed by editing one file — every installed copy picks it up.

The catalog is read from GitHub first, our website as a mirror, then a local cache, then the copy
built into the binary. GitHub comes first on purpose: serving it ourselves would put an IP in our
logs on every launch, and we have no reason to hold that.

## Building

Requires the .NET 8 SDK and the `common` submodule, which carries the data catalogs the build checks
its language tables against. Every other dependency comes from NuGet: unlike the mod, nothing has to
be copied in by hand.

```bash
git submodule update --init --recursive
dotnet build -c Release
dotnet run --project src/UnityGameTranslator.Manager.Gui -- scan
```

`Gui` is the executable and `Cli` is a library it links in — one binary, two faces.

Packaging the release files (`prepare-release.ps1`, PowerShell 7) also needs **Docker** for Linux:
the AppImage is built in a container with `appimagetool`, which the script downloads once and checks
against a pinned checksum. `-Rid win-x64` builds Windows only and needs no Docker.

The macOS app (`-Rid osx-x64,osx-arm64`) is built anywhere, but signed on a Mac: an unsigned app is
reported as damaged once downloaded. Run the script on macOS, where it uses Apple's `codesign`, or
pass `-MacSigner` a script block that signs the bundle on a Mac and writes the archive.

## Project layout

```
src/
├── UnityGameTranslator.Manager.Core/   Everything: detection, catalog, install, receipts
│   ├── Platform/                         The only OS-specific code (IPlatform + adapters)
│   ├── Detection/                        Games, runtimes, Unity versions, loaders, anti-cheat
│   ├── Catalog/                          Loader catalog, fetched and cached
│   ├── Api/                              Read-only, anonymous calls to the community site
│   └── Model/                            Shared types
├── UnityGameTranslator.Manager.Cli/    Command line face (a library, not a program)
└── UnityGameTranslator.Manager.Gui/    The executable: window, and the entry point of both
```

Same shape as the mod: one shared trunk holding all the logic, thin adapters for what genuinely
differs. The command line is not a lesser version of the interface — it reaches the same engine.

## Related

Five repositories, one product — [see it live][live].

- [UnityGameTranslator][mod] — the mod this tool installs: it translates a game while you play, and shows the translations prepared here
- [UnityGameTranslator-website][website] — where translations are shared, reviewed and merged
- [unitygametranslator-common][common] — the rules the mod and this tool both answer to, written once
- [unitygametranslator-catalogs][catalogs] — reference data: languages, AI models, mod loaders

[mod]: https://github.com/djethino/UnityGameTranslator
[website]: https://github.com/djethino/UnityGameTranslator-website
[common]: https://github.com/djethino/unitygametranslator-common
[catalogs]: https://github.com/djethino/unitygametranslator-catalogs
[live]: https://unitygametranslator.asymptomatikgames.com

## Acknowledgments

- **[Avalonia](https://github.com/AvaloniaUI/Avalonia)** — cross-platform .NET UI framework
- **[Inter](https://github.com/rsms/inter)** by Rasmus Andersson — the font the window renders with
- **[AssetRipper/Tpk](https://github.com/AssetRipper/Tpk)** and the **[LZMA SDK](https://www.7-zip.org/sdk.html)** by Igor Pavlov — Unity's class layouts and the decompression a game's own fonts are read with
- **[BepInEx](https://github.com/BepInEx/BepInEx)** and **[MelonLoader](https://github.com/LavaGang/MelonLoader)** by LavaGang — the mod loaders this tool installs, downloaded from their own release pages and never redistributed here
- **[Ollama](https://github.com/ollama/ollama)** — the local model server this tool offers to install, the same way and on the same terms. It is what makes translating for free on your own machine a real option

See [THIRD_PARTY_LICENSES.md](THIRD_PARTY_LICENSES.md) for full license details — including the
models Ollama downloads, which carry their own terms and are not covered by its licence.

## License

AGPL-3.0. See [LICENSE](LICENSE) and [LICENSING.md](LICENSING.md).

Third-party components are listed in [THIRD_PARTY_LICENSES.md](THIRD_PARTY_LICENSES.md). This
tool downloads BepInEx and MelonLoader from their official releases; it does not redistribute
them.
